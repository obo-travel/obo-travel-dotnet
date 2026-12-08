// Run this by hand only (dotnet run). Every request to /weekends/{city} that is not
// cached makes two catalogue calls to the OBO Travel server; put it behind your own
// rate limit if it is public.
//
// GET /weekends/{city} resolves the city with search_destinations, asks
// find_cheapest_weekends for it and keeps the answer in memory for 12 hours.
// Nothing runs at start-up: no warm-up, no background work, no timer. When the
// server asks us to wait, every uncached request answers 503 without a call until then.
//
// Configuration (appsettings or environment; user secrets in development):
//   OboTravel:BaseUrl   another MCP endpoint (optional)
//   OboTravel:ApiKey    a personal key (optional); never logged

using OneBookingOnline.OboTravel;

namespace OneBookingOnline.OboTravel.Samples.WeekendsApi;

/// <summary>The minimal API sample.</summary>
public static class Program
{
    /// <summary>Builds and runs the app.</summary>
    public static Task Main(string[] args) => CreateApp(args).RunAsync();

    /// <summary>Builds the app without starting it; the tests start it on 127.0.0.1 against a mock.</summary>
    /// <param name="args">The command line.</param>
    /// <param name="clock">The clock; the system clock when null (the tests pass their own).</param>
    public static WebApplication CreateApp(string[] args, TimeProvider? clock = null)
    {
        var builder = WebApplication.CreateBuilder(args);

        // One remembered "wait until" for the whole app, set when the server asks us to wait.
        builder.Services.AddSingleton(new ServerWait(clock ?? TimeProvider.System));

        // At most this many cities are kept; each answer counts as one.
        builder.Services.AddMemoryCache(cache => cache.SizeLimit = WeekendsEndpoint.MaxCachedCities);

        // The client is built on the first request, from configuration. Neither value is logged.
        builder.Services.AddOboTravel(provider =>
        {
            var config = provider.GetRequiredService<IConfiguration>();
            var baseUrl = config["OboTravel:BaseUrl"];
            return new OboTravelOptions
            {
                BaseUrl = string.IsNullOrWhiteSpace(baseUrl) ? OboTravelDefaults.BaseUrl : baseUrl,
                ApiKey = config["OboTravel:ApiKey"],
            };
        });

        var app = builder.Build();
        app.MapGet("/weekends/{city}", WeekendsEndpoint.HandleAsync);
        return app;
    }
}
