using Microsoft.Extensions.DependencyInjection;
using static OneBookingOnline.OboTravel.Tests.TestSupport;

namespace OneBookingOnline.OboTravel.Tests;

public sealed class DependencyInjectionTests : IDisposable
{
    private readonly MockMcpServer _mock = new();

    public void Dispose() => _mock.Dispose();

    [Fact]
    public async Task ResolvesOneSingletonWithTheOptionsApplied()
    {
        var services = new ServiceCollection();
        Assert.Same(services, services.AddOboTravel(new OboTravelOptions
        {
            BaseUrl = _mock.Url,
            ApiKey = Key,
            UserAgent = "di-test/1.0",
            SourceContext = "di-test",
        }));
        Assert.Single(services, d => d.ServiceType == typeof(OboTravelClient));

        using var provider = services.BuildServiceProvider();
        var client = provider.GetRequiredService<OboTravelClient>();
        Assert.Same(client, provider.GetRequiredService<OboTravelClient>());
        using (var scope = provider.CreateScope())
        {
            Assert.Same(client, scope.ServiceProvider.GetRequiredService<OboTravelClient>());
        }

        Assert.Equal(_mock.Url, client.BaseUrl);
        Assert.True(client.HasApiKey);
        Assert.Equal("di-test", client.SourceContext);
        Assert.DoesNotContain(Key, client.ToString(), StringComparison.Ordinal);

        await client.PingAsync();
        var request = _mock.OnlyRequest();
        Assert.Equal(Key, request.Header("X-OBO-Key"));
        Assert.Equal("di-test/1.0", request.Header("User-Agent"));
    }

    [Fact]
    public void TheFactoryOverloadIsCalledOnceAndASecondRegistrationChangesNothing()
    {
        var calls = 0;
        var services = new ServiceCollection();
        services.AddOboTravel(_ =>
        {
            calls++;
            return new OboTravelOptions { BaseUrl = _mock.Url };
        });
        services.AddOboTravel(new OboTravelOptions { BaseUrl = "https://example.com/mcp" });
        Assert.Single(services, d => d.ServiceType == typeof(OboTravelClient));

        using var provider = services.BuildServiceProvider();
        Assert.Equal(0, calls);
        var client = provider.GetRequiredService<OboTravelClient>();
        provider.GetRequiredService<OboTravelClient>();
        Assert.Equal(1, calls);
        Assert.Equal(_mock.Url, client.BaseUrl);
    }

    [Fact]
    public void TheDefaultsPointAtThePublicEndpointWithoutAnyCall()
    {
        using var provider = new ServiceCollection().AddOboTravel().BuildServiceProvider();
        var client = provider.GetRequiredService<OboTravelClient>();
        Assert.Equal(OboTravelDefaults.BaseUrl, client.BaseUrl);
        Assert.False(client.HasApiKey);
        Assert.Equal(OboTravelDefaults.SourceContext, client.SourceContext);
    }

    [Fact]
    public void AKeyOverPlainHttpToARemoteHostIsRefusedWhenTheClientIsBuilt()
    {
        var services = new ServiceCollection().AddOboTravel(new OboTravelOptions { BaseUrl = "http://example.com/mcp", ApiKey = Key });
        using var provider = services.BuildServiceProvider();
        var e = Assert.Throws<ArgumentException>(() => provider.GetRequiredService<OboTravelClient>());
        Assert.Contains("needs an https base URL", e.Message);
        Assert.DoesNotContain(Key, e.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DisposingTheProviderDisposesTheClient()
    {
        var provider = new ServiceCollection().AddOboTravel(new OboTravelOptions { BaseUrl = _mock.Url }).BuildServiceProvider();
        var client = provider.GetRequiredService<OboTravelClient>();
        await client.PingAsync();
        provider.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.PingAsync());
        Assert.Single(_mock.Requests);
    }

    [Fact]
    public async Task TheClientDoesNotFollowARedirect()
    {
        _mock.CurrentMode = MockMcpServer.Mode.Redirect;
        using var provider = new ServiceCollection().AddOboTravel(new OboTravelOptions { BaseUrl = _mock.Url }).BuildServiceProvider();
        var client = provider.GetRequiredService<OboTravelClient>();
        var e = await Fails<TransportException>(() => client.PingAsync());
        Assert.Equal(ErrorCodes.Redirect, e.Code);
        Assert.Equal(302, e.Status);
        Assert.Equal("/mcp", _mock.OnlyRequest().Path);
    }
}
