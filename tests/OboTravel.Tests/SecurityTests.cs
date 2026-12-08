using static OneBookingOnline.OboTravel.Tests.TestSupport;

namespace OneBookingOnline.OboTravel.Tests;

public sealed class SecurityTests : IDisposable
{
    private readonly MockMcpServer _mock = new();

    public void Dispose() => _mock.Dispose();

    private static void AssertNoKey(string where, string? text) =>
        Assert.False((text ?? "").Contains(Key, StringComparison.Ordinal), $"{where} shows the key: {text}");

    private static void AssertNoKeyIn(Exception e)
    {
        AssertNoKey("message", e.Message);
        AssertNoKey("ToString", e.ToString());
        Assert.Null(e.InnerException);
        Assert.Empty(e.Data);
        if (e is OboTravelException o)
        {
            AssertNoKey("suggested action", o.SuggestedAction);
            AssertNoKey("details", o.Details.GetRawText());
        }
    }

    [Fact]
    public async Task TheKeyIsSentInTheHeader()
    {
        using var client = NewClient(_mock.Url, apiKey: Key);
        await client.GetHotelDetailsAsync(new() { HotelId = "h_example_001" });
        Assert.Equal(Key, _mock.OnlyRequest().Header("X-OBO-Key"));
        Assert.True(client.HasApiKey);
    }

    [Theory]
    [InlineData("http://example.com/mcp")]
    [InlineData("http://10.0.0.1/mcp")]
    [InlineData("http://localhost.example.com/mcp")]
    [InlineData("http://127.0.0.2/mcp")]
    public void TheKeyIsRefusedOverRemotePlainHttp(string url)
    {
        var e = Assert.Throws<ArgumentException>(() => NewClient(url, apiKey: Key));
        AssertNoKey("message", e.ToString());
        Assert.Contains("needs an https base URL", e.Message);
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        Assert.Throws<ArgumentException>(() => new OboTravelClient(new OboTravelOptions { BaseUrl = url, ApiKey = Key }, handler));
    }

    [Theory]
    [InlineData("http://localhost:8080/mcp")]
    [InlineData("http://127.0.0.1/mcp")]
    [InlineData("http://[::1]:9000/mcp")]
    [InlineData("https://example.com/mcp")]
    public void TheKeyIsAllowedOverHttpsAndLoopback(string url)
    {
        using var client = NewClient(url, apiKey: Key);
        Assert.True(client.HasApiKey);
    }

    [Fact]
    public void PlainHttpWithoutAKeyIsAllowedAnywhere()
    {
        using var client = NewClient("http://example.com/mcp");
        Assert.False(client.HasApiKey);
    }

    [Theory]
    [InlineData("fake-key-for-tests-only\n")]
    [InlineData("fake-key-for-tests-only\r\n")]
    [InlineData("fake-key\u0000-for-tests-only")]
    [InlineData("fake-key-for-tests-\u00e9only")]
    public void AKeyWithAControlCharacterIsRefusedWithAFixedText(string key)
    {
        var e = Assert.Throws<ArgumentException>(() => NewClient("https://example.com/mcp", apiKey: key));
        Assert.Equal(
            "the API key may hold only printable ASCII characters (is there a line break at its end?) (Parameter 'ApiKey')",
            e.Message);
        AssertNoKey("ToString", e.ToString());
    }

    [Fact]
    public void ToStringNeverShowsTheKey()
    {
        var options = new OboTravelOptions { BaseUrl = _mock.Url, ApiKey = Key };
        using var client = new OboTravelClient(options);
        AssertNoKey("options", options.ToString());
        AssertNoKey("client", client.ToString());
        AssertNoKey("interpolated", $"{options} {client}");
        Assert.Contains("ApiKey = set", client.ToString());
        Assert.Contains("ApiKey = set", options.ToString());
        Assert.Contains("ApiKey = none", new OboTravelOptions().ToString());
        Assert.False(typeof(OboTravelOptions).GetProperty(nameof(OboTravelOptions.ApiKey))!.GetMethod!.IsPublic);
    }

    [Fact]
    public async Task NoExceptionShowsTheKey()
    {
        using var client = NewClient(_mock.Url, apiKey: Key);
        foreach (var mode in Enum.GetValues<MockMcpServer.Mode>().Where(m => m != MockMcpServer.Mode.Ok))
        {
            _mock.Reset();
            _mock.CurrentMode = mode;
            foreach (var call in new Func<Task>[] { () => client.GetHotelDetailsAsync(new() { HotelId = "h1" }), () => client.PingAsync() })
            {
                try
                {
                    await call();
                }
                catch (OboTravelException e)
                {
                    AssertNoKeyIn(e);
                }
            }
        }
    }

    /// <summary>A handler that fails with the key in its message and in an inner exception.</summary>
    private sealed class LeakyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var key = request.Headers.GetValues("X-OBO-Key").Single();
            throw new HttpRequestException($"connect failed while sending X-OBO-Key {key}", new IOException(key));
        }
    }

    [Fact]
    public async Task AHandlerThatThrowsWithTheKeyIsReplacedByAFixedText()
    {
        using var handler = new LeakyHandler();
        using var client = new OboTravelClient(new OboTravelOptions { BaseUrl = "https://example.invalid/mcp", ApiKey = Key }, handler);
        var e = await Fails<TransportException>(() => client.GetHotelDetailsAsync(new() { HotelId = "h1" }));
        Assert.Equal(ErrorCodes.NetworkError, e.Code);
        Assert.Equal("NETWORK_ERROR: could not reach the server (HttpRequestException)", e.Message);
        Assert.True(e.IsRetryable);
        AssertNoKeyIn(e);
        AssertNoKeyIn(await Fails<TransportException>(() => client.ListToolsAsync()));
    }

    [Fact]
    public async Task AServerThatEchoesTheKeyDoesNotLeakIt()
    {
        var body = $$$$"""{"jsonrpc":"2.0","id":1,"result":{"structuredContent":{"error":{"code":"INVALID_INPUT","message":"bad key {{{{Key}}}}","suggested_action":"drop {{{{Key}}}}","details":{"key":"{{{{Key}}}}","list":["x {{{{Key}}}}"]}}},"isError":true}}""";
        using (var server = new CannedServer(200, body))
        using (var client = NewClient(server.Url, apiKey: Key))
        {
            var e = await Fails<ToolException>(() => client.GetHotelDetailsAsync(new() { HotelId = "h1" }));
            AssertNoKeyIn(e);
            Assert.Equal("tool error INVALID_INPUT: bad key [hidden]", e.Message);
            Assert.Equal("drop [hidden]", e.SuggestedAction);
            Assert.DoesNotContain(Key, e.Details.GetRawText());
            Assert.Equal("[hidden]", e.Details.GetProperty("key").GetString());
            Assert.Equal("x [hidden]", e.Details.GetProperty("list")[0].GetString());
        }

        var rpc = $$$$"""{"jsonrpc":"2.0","id":1,"error":{"code":-32602,"message":"bad key {{{{Key}}}}","data":{"echo":"{{{{Key}}}}"}}}""";
        using (var server = new CannedServer(200, rpc))
        using (var client = NewClient(server.Url, apiKey: Key))
        {
            var e = await Fails<TransportException>(() => client.PingAsync());
            AssertNoKeyIn(e);
            Assert.Equal("RPC_ERROR: bad key [hidden]", e.Message);
            Assert.Equal("[hidden]", e.Details.GetProperty("echo").GetString());
        }
    }

    [Fact]
    public async Task ToolErrorDetailsOfEveryShapeSurviveWithAKeySet()
    {
        // An ordinary error shape: a list of objects, nested lists, numbers, booleans and null; no key repeated.
        var body = """{"jsonrpc":"2.0","id":1,"result":{"structuredContent":{"error":{"code":"DESTINATION_AMBIGUOUS","message":"Which one?","details":{"candidates":[{"name":"Paris","destination_id":"d1","score":0.9,"exact":true},{"name":"Paris, Texas","destination_id":"d2","score":0.4,"exact":false}],"grid":[[1,2],[3]],"note":null,"count":2}}},"isError":true}}""";
        using var server = new CannedServer(200, body);
        using var client = NewClient(server.Url, apiKey: Key);
        var e = await Fails<ToolException>(() => client.GetHotelDetailsAsync(new() { HotelId = "h1" }));
        Assert.Equal("DESTINATION_AMBIGUOUS", e.Code);
        var candidates = e.Details.GetProperty("candidates");
        Assert.Equal(2, candidates.GetArrayLength());
        Assert.Equal("Paris, Texas", candidates[1].GetProperty("name").GetString());
        Assert.Equal(0.4, candidates[1].GetProperty("score").GetDouble());
        Assert.False(candidates[1].GetProperty("exact").GetBoolean());
        Assert.Equal(3, e.Details.GetProperty("grid")[1][0].GetInt32());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, e.Details.GetProperty("note").ValueKind);
        Assert.Equal(2, e.Details.GetProperty("count").GetInt32());
    }

    [Fact]
    public void AHandlerThatFollowsRedirectsIsRefused()
    {
        var options = new OboTravelOptions { BaseUrl = _mock.Url };
        using var clientHandler = new HttpClientHandler();
        Assert.Throws<ArgumentException>(() => new OboTravelClient(options, clientHandler));
        using var socketsHandler = new SocketsHttpHandler();
        Assert.Throws<ArgumentException>(() => new OboTravelClient(options, socketsHandler));
        using var wrapped = new PassThrough { InnerHandler = new HttpClientHandler() };
        var e = Assert.Throws<ArgumentException>(() => new OboTravelClient(options, wrapped));
        Assert.StartsWith("the handler follows redirects", e.Message);
    }

    [Fact]
    public async Task AHandlerWithoutRedirectsWorksAndA3xxIsStillAnError()
    {
        using var handler = new PassThrough { InnerHandler = new SocketsHttpHandler { AllowAutoRedirect = false } };
        using (var client = new OboTravelClient(new OboTravelOptions { BaseUrl = _mock.Url, ApiKey = Key }, handler))
        {
            Assert.Equal("Harbour View Hotel", (await client.GetHotelDetailsAsync(new() { HotelId = "h1" })).Hotel!.Name);
            Assert.Equal(1, handler.Calls);

            _mock.Reset();
            _mock.CurrentMode = MockMcpServer.Mode.Redirect;
            Assert.Equal(ErrorCodes.Redirect, (await Fails<TransportException>(() => client.PingAsync())).Code);
            Assert.Equal("/mcp", _mock.OnlyRequest().Path);
        }

        // Disposing the client leaves a passed handler usable.
        using var again = new OboTravelClient(new OboTravelOptions { BaseUrl = _mock.Url }, handler);
        _mock.Reset();
        await again.PingAsync();
    }

    private sealed class PassThrough : DelegatingHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return base.SendAsync(request, cancellationToken);
        }
    }
}
