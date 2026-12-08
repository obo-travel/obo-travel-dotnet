using QuickstartProgram = OneBookingOnline.OboTravel.Samples.Quickstart.Program;

namespace OneBookingOnline.OboTravel.Tests;

public sealed class QuickstartTests
{
    [Fact]
    public async Task QuickstartRunsAgainstTheMock()
    {
        using var mock = new MockMcpServer();
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = await QuickstartProgram.RunAsync(["--base-url", mock.Url], output, error);
        var text = output.ToString();
        Assert.True(exit == 0, error.ToString());
        Assert.Contains("Destination: Lisbon (d_example_lisbon)", text);
        Assert.Contains("  2027-05-14 to 2027-05-16: 180 USD", text);
        Assert.Contains("  2027-05-21 to 2027-05-23: 200 USD", text);
        Assert.Contains("Search link: https://", text);
        var tools = mock.Requests.Select(r => r.Body!["params"]!["name"]!.GetValue<string>()).ToList();
        Assert.Equal(["search_destinations", "find_cheapest_weekends"], tools);
    }

    [Fact]
    public async Task QuickstartReportsAnErrorWithExitCodeOne()
    {
        using var mock = new MockMcpServer { CurrentMode = MockMcpServer.Mode.Http503 };
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(1, await QuickstartProgram.RunAsync(["--base-url", mock.Url], output, error));
        Assert.Contains("UNAVAILABLE", error.ToString());
    }
}
