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
    private WebApplication _app = null!;

    public async Task InitializeAsync()
    {
        _app = WeekendsProgram.CreateApp(
        [
            "--urls=http://127.0.0.1:0",
            "--OboTravel:BaseUrl=" + _mock.Url,
            "--Logging:LogLevel:Default=Warning",
        ]);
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
    public async Task ARetryableErrorWithAHintMapsTo429WithRetryAfter()
    {
        _mock.CurrentMode = MockMcpServer.Mode.RateLimited;
        var response = await _http.GetAsync("/weekends/Lisbon");
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(30), response.Headers.RetryAfter!.Delta);
        Assert.Equal("RATE_LIMITED", JsonNode.Parse(await response.Content.ReadAsStringAsync())!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task ACityOutsideTwoTo80CharactersIsRefusedWithoutACall()
    {
        var response = await _http.GetAsync("/weekends/x");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_mock.Requests);
    }
}
