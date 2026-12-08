using System.Text.Json;
using System.Text.Json.Nodes;
using static OneBookingOnline.OboTravel.Tests.TestSupport;

namespace OneBookingOnline.OboTravel.Tests;

public sealed class MyIdeas
{
    public string? Theme { get; set; }

    public List<MyIdea> Ideas { get; set; } = [];
}

public sealed class MyIdea
{
    [System.Text.Json.Serialization.JsonPropertyName("hotels_on_obo")]
    public int? Count { get; set; }
}

public sealed class ProtocolTests : IDisposable
{
    private readonly MockMcpServer _mock = new();
    private readonly OboTravelClient _client;

    public ProtocolTests() => _client = NewClient(_mock.Url);

    public void Dispose()
    {
        _client.Dispose();
        _mock.Dispose();
    }

    [Fact]
    public async Task InitializePingAndListTools()
    {
        var info = await _client.InitializeAsync();
        Assert.Equal("2025-06-18", info.ProtocolVersion);
        Assert.Equal("obo-travel-mock", info.ServerInfo!.Name);
        Assert.False(string.IsNullOrEmpty(info.Instructions));
        var parameters = _mock.OnlyRequest().Body!["params"]!;
        Assert.Equal("2025-06-18", parameters["protocolVersion"]!.GetValue<string>());
        Assert.Equal("obo-travel-csharp", parameters["clientInfo"]!["name"]!.GetValue<string>());
        Assert.Equal("0.1.0", parameters["clientInfo"]!["version"]!.GetValue<string>());

        _mock.Reset();
        Assert.Equal("2024-11-05", (await _client.InitializeAsync("2024-11-05")).ProtocolVersion);

        _mock.Reset();
        await _client.PingAsync();
        Assert.Equal("ping", _mock.OnlyRequest().Method);
        Assert.Null(_mock.OnlyRequest().Body!["params"]);

        _mock.Reset();
        var tools = await _client.ListToolsAsync();
        _mock.OnlyRequest();
        Assert.Equal(14, tools.Count);
        Assert.Equal(OboTravelDefaults.ToolNames.Order(), tools.Select(t => t.Name!).Order());
        Assert.All(tools, t =>
        {
            Assert.Equal(JsonValueKind.Object, t.InputSchema!.Value.ValueKind);
            Assert.False(string.IsNullOrEmpty(t.Description));
            Assert.Equal(JsonValueKind.Object, t.Raw.ValueKind);
        });
    }

    [Fact]
    public async Task CallToolReturnsStructuredTextAndCorrelationId()
    {
        var result = await _client.CallToolAsync("get_trip_ideas", new JsonObject { ["theme"] = "beach" });
        Assert.Equal("corr_mock_0001", result.CorrelationId);
        Assert.Equal("get_trip_ideas", result.Name);
        Assert.False(string.IsNullOrEmpty(result.Text));
        Assert.Equal("city_break", result.Structured.GetProperty("theme").GetString());
        Assert.False(result.Raw.GetProperty("isError").GetBoolean());
        Assert.Equal("beach", _mock.OnlyRequest().Arguments["theme"]!.GetValue<string>());

        var mine = result.Read<MyIdeas>();
        Assert.Equal("city_break", mine.Theme);
        Assert.Equal(100, mine.Ideas[0].Count);
        Assert.Equal("city_break", result.Read<TripIdeas>().Theme);

        _mock.Reset();
        await _client.CallToolAsync("get_trip_ideas");
        Assert.Empty(_mock.OnlyRequest().Arguments);
    }

    [Fact]
    public async Task StructuredContentIsReadFromTheTextWhenMissing()
    {
        const string body = """{"jsonrpc":"2.0","id":1,"result":{"content":[{"type":"text","text":"{\"theme\":\"beach\",\"ideas\":[{\"city\":\"Faro\"}]}"}],"isError":false}}""";
        using var server = new CannedServer(200, body);
        using var client = NewClient(server.Url);
        var ideas = await client.GetTripIdeasAsync();
        Assert.Equal("beach", ideas.Theme);
        Assert.Equal("Faro", ideas.Ideas[0].City);
    }

    [Fact]
    public async Task UnknownMissingAndChangedFieldsAreTolerated()
    {
        const string structured = """
            {"results":[{"hotel_id":"h1","name":"X","stars":"four","new_field":{"a":1},
              "price":{"total":{"amount":10,"currency":"USD"},"extra_charges":"none","taxes_included":"yes"},
              "guest_rating":[1],"recommendation":{"reasons":["ok",3,null]}}, 7, null],
             "total":"many","nights":3.0,"offset":2.5,"freshness":"recent","brand_new":true,"unrecognized_arguments":{"a":1}}
            """;
        using (var server = new CannedServer(200, ToolAnswer(structured)))
        using (var client = NewClient(server.Url))
        {
            var res = await client.SearchHotelsAsync(new() { CheckIn = "2027-05-12", CheckOut = "2027-05-13" });
            var hotel = Assert.Single(res.Results);
            Assert.Equal("h1", hotel.HotelId);
            Assert.Null(hotel.Stars);
            Assert.Null(hotel.GuestRating);
            Assert.Equal("10 USD", hotel.Price!.ToString());
            Assert.Empty(hotel.Price.ExtraCharges);
            Assert.Null(hotel.Price.TaxesIncluded);
            Assert.Equal(["ok"], hotel.Recommendation!.Reasons);
            Assert.Null(res.Total);
            Assert.Equal(3, res.Nights);
            Assert.Null(res.Offset);
            Assert.Null(res.Freshness);
            Assert.Empty(res.UnrecognizedArguments);
            Assert.True(res.Raw.GetProperty("brand_new").GetBoolean());
            Assert.Contains("new_field", res.Raw.GetProperty("results").GetRawText());
        }

        using (var server = new CannedServer(200, ToolAnswer("{}")))
        using (var client = NewClient(server.Url))
        {
            var empty = await client.GetHotelOffersAsync(new() { HotelId = "h1", CheckIn = "2027-05-12", CheckOut = "2027-05-13" });
            Assert.Empty(empty.Offers);
            Assert.Null(empty.Hotel);
        }

        using (var server = new CannedServer(200, ToolAnswer("""{"nights":{"2027-05-01":"n/a","2027-05-02":95},"hotel":"Harbour"}""")))
        using (var client = NewClient(server.Url))
        {
            var calendar = await client.GetPriceCalendarAsync(new() { HotelId = "h1", StartDate = "2027-05-01" });
            Assert.Null(calendar.Nights["2027-05-01"]);
            Assert.Equal(95m, calendar.Nights["2027-05-02"]);
            Assert.Null(calendar.Hotel);
        }
    }

    [Fact]
    public async Task SearchDestinationsWithoutQueryReadsDestinations()
    {
        using var server = new CannedServer(200, ToolAnswer("""{"destinations":[{"destination_id":"d1","name":"Faro"}],"count":1}"""));
        using var client = NewClient(server.Url);
        var res = await client.SearchDestinationsAsync(new() { Country = "PT" });
        Assert.Equal("Faro", Assert.Single(res.Candidates).Name);
        Assert.False(res.Raw.TryGetProperty("candidates", out _));
    }

    [Fact]
    public async Task Headers()
    {
        await _client.PingAsync();
        var request = _mock.OnlyRequest();
        Assert.StartsWith("application/json", request.Header("Content-Type"));
        Assert.Equal("application/json", request.Header("Accept"));
        Assert.Equal("obo-travel-csharp/0.1.0", request.Header("User-Agent"));
        Assert.Null(request.Header("X-OBO-Key"));
        Assert.Null(request.Header("Cookie"));

        _mock.Reset();
        using (var mine = NewClient(_mock.Url, userAgent: "my-tool/1.0"))
        {
            await mine.PingAsync();
        }

        Assert.Equal("my-tool/1.0", _mock.OnlyRequest().Header("User-Agent"));

        _mock.Reset();
        using (var none = NewClient(_mock.Url, userAgent: null))
        {
            await none.PingAsync();
        }

        Assert.Null(_mock.OnlyRequest().Header("User-Agent"));
    }

    [Fact]
    public async Task ConcurrentCallsUseUniqueIds()
    {
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => _client.GetTripIdeasAsync()));
        var ids = _mock.Requests.Select(r => r.Body!["id"]!.ToJsonString()).ToHashSet();
        Assert.Equal(8, ids.Count);
    }

    [Fact]
    public void OptionsValidateAndHaveDefaults()
    {
        Assert.Throws<ArgumentException>(() => new OboTravelClient(new OboTravelOptions { BaseUrl = "ftp://example.com/mcp" }));
        Assert.Throws<ArgumentException>(() => new OboTravelClient(new OboTravelOptions { BaseUrl = "not a url" }));
        Assert.Throws<ArgumentException>(() => new OboTravelClient(new OboTravelOptions { Timeout = TimeSpan.Zero }));
        Assert.Throws<ArgumentException>(() => new OboTravelClient(new OboTravelOptions { Timeout = TimeSpan.FromSeconds(-1) }));
        Assert.Throws<ArgumentException>(() => new OboTravelClient(new OboTravelOptions { Timeout = Timeout.InfiniteTimeSpan }));
        Assert.Throws<ArgumentException>(() => new OboTravelClient(new OboTravelOptions { MaxResponseBytes = 0 }));
        Assert.Throws<ArgumentException>(() => new OboTravelClient(new OboTravelOptions { MaxResponseBytes = long.MaxValue }));
        using var largest = new OboTravelClient(new OboTravelOptions { MaxResponseBytes = int.MaxValue });
        Assert.Throws<ArgumentException>(() => new OboTravelClient(new OboTravelOptions { UserAgent = "agent\n" }));

        var defaults = new OboTravelOptions();
        Assert.Equal("https://onebookingonline.com/mcp", defaults.BaseUrl);
        Assert.Equal(TimeSpan.FromSeconds(30), defaults.Timeout);
        Assert.Equal("obo-travel-csharp/0.1.0", defaults.UserAgent);
        Assert.Equal("github-csharp", defaults.SourceContext);
        Assert.Equal(8L * 1024 * 1024, defaults.MaxResponseBytes);
        Assert.False(defaults.HasApiKey);
        Assert.False(new OboTravelOptions { ApiKey = "" }.HasApiKey);
        using var client = new OboTravelClient();
        Assert.Equal("github-csharp", client.SourceContext);
        Assert.False(client.HasApiKey);
    }

    [Fact]
    public void LiveToolsAreMarked()
    {
        Assert.True(OboTravelDefaults.IsLiveTool("search_hotels"));
        Assert.False(OboTravelDefaults.IsLiveTool("find_cheapest_weekends"));
        Assert.Equal(8, OboTravelDefaults.ToolNames.Count(OboTravelDefaults.IsLiveTool));
    }

    [Fact]
    public async Task InvalidArgumentsSendNothing()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => _client.GetHotelDetailsAsync(null!));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => _client.CallToolAsync(""));
        Assert.Empty(_mock.Requests);
    }

    [Fact]
    public async Task ADisposedClientRefusesToSend()
    {
        var client = NewClient(_mock.Url);
        client.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.PingAsync());
        Assert.Empty(_mock.Requests);
    }
}
