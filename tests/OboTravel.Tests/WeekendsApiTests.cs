using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using WeekendsProgram = OneBookingOnline.OboTravel.Samples.WeekendsApi.Program;

namespace OneBookingOnline.OboTravel.Tests;

/// <summary>
/// Starts the sample's own request pipeline in this process, on 127.0.0.1 with a free port,
/// pointed at the mock. No package beyond the framework is needed.
/// </summary>
public sealed class WeekendsApiTests : IAsyncLifetime
{
    private readonly MockMcpServer _mock = new();
    private readonly HttpClient _http = new();
    private readonly TestClock _clock = new();
    private WebApplication _app = null!;

    public async Task InitializeAsync()
    {
        _app = WeekendsProgram.CreateApp(
        [
            "--urls=http://127.0.0.1:0",
            "--OboTravel:BaseUrl=" + _mock.Url,
            "--Logging:LogLevel:Default=Warning",
        ], _clock);
        await _app.StartAsync();
        _http.BaseAddress = new Uri(_app.Urls.First());
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
        _mock.Dispose();
    }

    private List<string> ToolsCalled() =>
        _mock.Requests.Select(r => r.Body!["params"]!["name"]!.GetValue<string>()).ToList();

    [Fact]
    public void NothingIsCalledAtStartUp()
    {
        Assert.Empty(_mock.Requests);
    }

    [Fact]
    public async Task ASecondRequestForTheSameCityIsServedFromTheCache()
    {
        var first = await _http.GetAsync("/weekends/Lisbon");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var list = JsonNode.Parse(await first.Content.ReadAsStringAsync())!.AsArray();
        Assert.Equal(2, list.Count);
        Assert.Equal("2027-05-14", list[0]!["check_in"]!.GetValue<string>());
        Assert.Equal("2027-05-16", list[0]!["check_out"]!.GetValue<string>());
        Assert.Equal("180 USD", list[0]!["total"]!.GetValue<string>());
        var fixture = MockMcpServer.Fixture("find_cheapest_weekends");
        Assert.Equal(
            fixture["weekends"]![0]!["search_url"]!.GetValue<string>(),
            list[0]!["search_url"]!.GetValue<string>());
        Assert.Equal(["search_destinations", "find_cheapest_weekends"], ToolsCalled());
        Assert.Equal("d_example_lisbon", _mock.Requests[1].Arguments["destination_id"]!.GetValue<string>());

        var second = await _http.GetAsync("/weekends/lisbon");
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(list.ToJsonString(), JsonNode.Parse(await second.Content.ReadAsStringAsync())!.ToJsonString());
        Assert.Equal(2, _mock.Requests.Count);
    }

    [Fact]
    public async Task AnErrorMapsTo502WithTheCodeOnly()
    {
        _mock.CurrentMode = MockMcpServer.Mode.ToolError;
        _mock.ErrorCode = "DESTINATION_AMBIGUOUS";
        var response = await _http.GetAsync("/weekends/Lisbon");
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal("DESTINATION_AMBIGUOUS", body["code"]!.GetValue<string>());
        Assert.DoesNotContain("Mock tool error", body.ToJsonString());
        Assert.Single(_mock.Requests);

        // An error is not cached: the next request calls again.
        _mock.CurrentMode = MockMcpServer.Mode.Ok;
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync("/weekends/Lisbon")).StatusCode);
        Assert.Equal(3, _mock.Requests.Count);
    }

    [Fact]
    public async Task ATransportErrorMapsTo502WithItsCode()
    {
        _mock.CurrentMode = MockMcpServer.Mode.Http401;
        var response = await _http.GetAsync("/weekends/Lisbon");
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("INVALID_API_KEY", JsonNode.Parse(await response.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task ARetryableErrorWithAHintMapsTo503WithRetryAfter()
    {
        _mock.CurrentMode = MockMcpServer.Mode.RateLimited;
        var response = await _http.GetAsync("/weekends/Lisbon");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(30), response.Headers.RetryAfter!.Delta);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal("RATE_LIMITED", body["code"]!.GetValue<string>());
        Assert.True(body["retryable"]!.GetValue<bool>());
        Assert.Single(_mock.Requests);
    }

    [Fact]
    public async Task WhileTheServerAsksToWaitNoCallIsMadeButCachedCitiesAreServed()
    {
        // Lisbon is cached first.
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync("/weekends/Lisbon")).StatusCode);
        Assert.Equal(2, _mock.Requests.Count);

        // The server asks to wait 30 seconds.
        _mock.CurrentMode = MockMcpServer.Mode.RateLimited;
        var first = await _http.GetAsync("/weekends/Porto");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(30), first.Headers.RetryAfter!.Delta);
        Assert.Equal(3, _mock.Requests.Count);

        // Even with the server well again, another city makes no call until the time has passed.
        _mock.CurrentMode = MockMcpServer.Mode.Ok;
        _clock.Advance(TimeSpan.FromSeconds(10.5));
        var other = await _http.GetAsync("/weekends/Madrid");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, other.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(20), other.Headers.RetryAfter!.Delta);
        var body = JsonNode.Parse(await other.Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal("RATE_LIMITED", body["code"]!.GetValue<string>());
        Assert.True(body["retryable"]!.GetValue<bool>());
        Assert.Equal(3, _mock.Requests.Count);

        // A cached city is still served during the wait.
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync("/weekends/lisbon")).StatusCode);
        Assert.Equal(3, _mock.Requests.Count);

        // The last part of a second still answers with Retry-After 1.
        _clock.Advance(TimeSpan.FromSeconds(19.3));
        var late = await _http.GetAsync("/weekends/Madrid");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, late.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(1), late.Headers.RetryAfter!.Delta);
        Assert.Equal(3, _mock.Requests.Count);

        // Once the time has passed, a call is made again.
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync("/weekends/Madrid")).StatusCode);
        Assert.Equal(5, _mock.Requests.Count);
    }

    [Fact]
    public async Task ACityOutsideTwoTo80CharactersIsRefusedWithoutACall()
    {
        var response = await _http.GetAsync("/weekends/x");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_mock.Requests);
    }
}

/// <summary>A clock that moves only when a test moves it.</summary>
internal sealed class TestClock : TimeProvider
{
    private readonly object _lock = new();
    private DateTimeOffset _now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock)
        {
            return _now;
        }
    }

    public void Advance(TimeSpan by)
    {
        lock (_lock)
        {
            _now += by;
        }
    }
}
