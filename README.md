# obo-travel-dotnet

A .NET client, written in C#, for the OBO Travel public MCP server, a read only hotel search service run by One Booking Online. It gives you one `async` method for each of the 14 public search tools, with request records and nullable result records, for .NET 8 and .NET 9, with no dependency beyond the framework.

Use it from this GitHub repository: clone it and add a project reference, or pack it into a local folder.

> **Warning:** this package is not on NuGet or any other registry. Build it only from the GitHub address shown here. A package named `OboTravel` on nuget.org or any other feed is not ours.

```bash
git clone https://github.com/obo-travel/obo-travel-dotnet
dotnet add MyApp/MyApp.csproj reference obo-travel-dotnet/src/OboTravel/OboTravel.csproj
```

```csharp
using OneBookingOnline.OboTravel;

using var client = new OboTravelClient();
var found = await client.SearchDestinationsAsync(new() { Query = "Lisbon" });
if (found.Candidates is [var place, ..])
{
    Console.WriteLine($"{place.Name} {place.DestinationId}");
    var result = await client.FindCheapestWeekendsAsync(new() { DestinationId = place.DestinationId, Weeks = 8 });
    foreach (var weekend in result.Weekends)
    {
        // Indicative totals from tracked prices: confirm with SearchHotelsAsync.
        Console.WriteLine($"{weekend.CheckIn} to {weekend.CheckOut} {weekend.Price?.ToString() ?? "no price"}");
    }
}
```

Against the mock server in the tests it prints (real answers differ). `samples/Quickstart` does the same with a little more output, and a test runs it against the mock:

```text
Lisbon d_example_lisbon
2027-05-14 to 2027-05-16 180 USD
2027-05-21 to 2027-05-23 200 USD
```

A separate project adds `AddOboTravel()` for dependency injection (see [Dependency injection](#dependency-injection)), and `samples/WeekendsApi` is a minimal API built on it (see [The WeekendsApi sample](#the-weekendsapi-sample)). This repository was first called `obo-travel-csharp`; a clone made under that name keeps working once its remote points at the new address: `git remote set-url origin https://github.com/obo-travel/obo-travel-dotnet`.

Both calls are catalogue tools: they answer from data the site already holds instead of running a live price search (a landmark lookup in `SearchDestinationsAsync` can still count as one live call). [The tool reference](https://onebookingonline.com/mcp) gives an overview; `ListToolsAsync()` returns every tool with its full input schema.

## Installing from a local folder

To use it as a package instead of a project reference, pack it into a folder and point your app at that folder. Same warning: the package exists only where you packed it.

```bash
cd obo-travel-dotnet
dotnet pack src/OboTravel -c Release -o ../local-packages
# only if you use AddOboTravel():
dotnet pack src/OboTravel.Extensions.DependencyInjection -c Release -o ../local-packages
```

Then map the package to that folder in your app's `nuget.config`, so `OboTravel` is never taken from another feed:

```xml
<configuration>
  <packageSources>
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
    <add key="obo-local" value="../local-packages" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="obo-local">
      <package pattern="OboTravel" />
      <package pattern="OboTravel.*" />
    </packageSource>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
```

```bash
dotnet add package OboTravel --version 0.1.0
```

## The client

```csharp
using var client = new OboTravelClient(new OboTravelOptions
{
    ApiKey = null,                      // optional personal key, sent as X-OBO-Key
    Timeout = TimeSpan.FromSeconds(30), // the default; bounds the whole call
    SourceContext = "github-dotnet",    // sent by GetBookingLinkAsync; null sends none
    // BaseUrl, UserAgent and MaxResponseBytes (default 8 MB) too
});
```

- One method per tool: `SearchDestinationsAsync`, `SearchHotelsAsync`, `GetHotelDetailsAsync`, `GetHotelOffersAsync`, `GetOfferPoliciesAsync`, `GetPriceCalendarAsync`, `FindDealsAsync`, `PlanTripsAsync`, `GetTripIdeasAsync`, `ListBrandHotelsAsync`, `CompareHotelsAsync`, `SearchFlexibleDatesAsync`, `FindCheapestWeekendsAsync`, `GetBookingLinkAsync`. Each takes a request record and a `CancellationToken`.
- Request records have `init` properties named after the server's arguments (`CheckIn` is sent as `check_in`); required ones are `required`. A `null` property is left out of the request; `false` and `0` are sent.
- Dates are `YYYY-MM-DD` strings. Occupancy: `Adults` (1 to 8 per room), `Children` (0 to 4 per room), `ChildrenAges`, and `Rooms` as a number (`Rooms = 2`) or one entry per room (`Rooms = Rooms.Of(new RoomSpec(2, [7]), new RoomSpec(1))`).
- Results are records (`HotelSearch`, `HotelOffers`, `WeekendSearch`, `BookingLink` and so on) with nullable properties; lists are empty rather than null. Unknown fields are ignored, missing ones stay null, a field whose JSON type changed stays null instead of failing the call, and `Raw` holds the structured answer as a `JsonElement`. New server fields never break your code; read them from `Raw`.
- Amounts are `decimal`. `Money.ToString()` and `Price.ToString()` give text such as `300 USD`, or an empty string without an amount.
- `CallToolAsync(name, JsonObject)` is the generic path. It returns a `ToolResult` with `Structured`, `Text`, `CorrelationId` and `Raw`; `Read<T>()` reads a class of your own with the same tolerance.
- `ListToolsAsync()`, `PingAsync()` and `InitializeAsync()` are there too. You do not need to call `InitializeAsync()` first: the server is stateless.
- Results carry links to the website (`BookingUrl`, `HotelUrl`, `SearchUrl`, `PlannerUrl`). Show them or pass them on exactly as received.
- `SearchHotelsAsync` returns one page per call. For the next page, call it again yourself with `Offset = result.NextOffset` while that is not null.
- Each method sends exactly one HTTP request. A client is safe for concurrent use: build one and keep it, and dispose it when you are done.
- `UserAgent = null` sends no User-Agent header at all: `HttpClient` adds none of its own.

### Your own HTTP handler

`new OboTravelClient(options, handler)` sends through your `HttpMessageHandler`, for a proxy, logging or tests. The handler's own redirect, cookie and proxy settings then apply, so the client refuses an `HttpClientHandler` or `SocketsHttpHandler` (also inside a chain of `DelegatingHandler`) whose `AllowAutoRedirect` is true: set it to false. Any 3xx that reaches the client is still an error. The client does not dispose a handler you pass. Without one, the client uses its own `SocketsHttpHandler` with redirects and cookies off.

## Dependency injection

`src/OboTravel.Extensions.DependencyInjection` is a separate project, so the client itself keeps no package dependency. Its only package dependency is `Microsoft.Extensions.DependencyInjection.Abstractions` 8.0.2 or newer; our own builds are locked to 8.0.2. It works on .NET 8 and .NET 9, also next to Microsoft.Extensions packages at 9.x.

> **Warning:** this package is not on NuGet or any other registry either. Build it only from the GitHub address shown here. A package named `OboTravel.Extensions.DependencyInjection` on nuget.org or any other feed is not ours.

```bash
dotnet add MyApp/MyApp.csproj reference obo-travel-dotnet/src/OboTravel.Extensions.DependencyInjection/OboTravel.Extensions.DependencyInjection.csproj
```

```csharp
using OneBookingOnline.OboTravel;

builder.Services.AddOboTravel();                                   // the defaults
builder.Services.AddOboTravel(new OboTravelOptions { Timeout = TimeSpan.FromSeconds(10) });
builder.Services.AddOboTravel(provider => new OboTravelOptions     // from configuration
{
    ApiKey = provider.GetRequiredService<IConfiguration>()["OboTravel:ApiKey"],
});
```

Then take `OboTravelClient` in a constructor or an endpoint parameter.

- It registers ONE `OboTravelClient` as a singleton and returns the `IServiceCollection`. When a client is already registered, a further call changes nothing.
- The client is built the first time it is asked for, with its own `SocketsHttpHandler` exactly as `new OboTravelClient(options)` builds it: redirects and cookies off. No `IHttpClientFactory` is used, so no other handler or redirect setting applies.
- The options are checked at that moment, with the same fixed texts as the constructor: a key over plain http to a remote host throws `ArgumentException`, and the message never repeats the key. The function form is called once.
- The container disposes the client when the container is disposed.

## The WeekendsApi sample

`samples/WeekendsApi` is an ASP.NET Core minimal API (.NET 8, no package beyond the framework). `GET /weekends/{city}` calls `SearchDestinationsAsync`, then `FindCheapestWeekendsAsync` (catalogue tools only, no live price search), keeps each city's answer in `IMemoryCache` for 12 hours and returns a small JSON list: check-in, check-out, the total as text and `search_url` exactly as received. Client errors become 502 with the error code, or 503 with `Retry-After` when the error is retryable and the server sent a hint; the sample then remembers that time and, until it has passed, answers 503 for every uncached city without calling our server. Nothing runs at start-up. The base URL and the optional key come from configuration (`OboTravel:BaseUrl`, `OboTravel:ApiKey`) and are never logged.

Run it by hand only (`dotnet run` in `samples/WeekendsApi`). Every request for a city that is not cached makes two catalogue calls to our server; if you make it public, put it behind your own rate limit. Its [README](samples/WeekendsApi/README.md) has the details. The tests start its request pipeline in their own process against the mock server.

## Errors and limits

A failed call throws an `OboTravelException`, an abstract class with two sealed subclasses:

```csharp
try
{
    await client.SearchHotelsAsync(new() { CheckIn = "2027-05-12", CheckOut = "2027-05-15", Destination = "Lisbon" });
}
catch (ToolException e)
{
    Console.WriteLine($"{e.Code} {e.Message} {e.SuggestedAction} {e.RetryAfter}");
}
catch (TransportException e)
{
    Console.WriteLine($"{e.Code} {e.Status} {e.RetryAfter}");
}
```

Both carry `Code`, `IsRetryable`, `RetryAfter` (a `TimeSpan?`), `Status`, `RpcCode`, `SuggestedAction`, `Details` (a `JsonElement` object) and `CorrelationId`. `IsRetryable` is the flag the server sent; without one it comes from the code. The codes are constants of `ErrorCodes`.

| Situation | Type and `Code` | Retryable |
| --- | --- | --- |
| `INVALID_INPUT`, `INVALID_DATES`, `INVALID_OCCUPANCY`, `DESTINATION_NOT_FOUND`, `DESTINATION_AMBIGUOUS`, `HOTEL_NOT_FOUND`, `UNSUPPORTED_CURRENCY` | `ToolException` | no |
| `NO_AVAILABILITY`, `UPSTREAM_TIMEOUT`, `UPSTREAM_ERROR`, `RATE_LIMITED`, `OFFER_EXPIRED`, `PRICE_CHANGED`, `TOOL_BUDGET_EXCEEDED`, `INTERNAL`, `OFFER_NOT_AVAILABLE` | `ToolException` | yes |
| A code this library does not know yet | `ToolException`, the code as sent | as the server says, else no |
| A tool error that carried no code | `ToolException`, `UNKNOWN_ERROR` | as the server says, else no |
| HTTP 401: the server did not accept the personal key | `TransportException`, `INVALID_API_KEY` | no |
| A limit hit on `tools/list` or `initialize` (JSON-RPC -32000) | `TransportException`, `RATE_LIMITED` | yes |
| HTTP 429 without a JSON-RPC body | `TransportException`, `RATE_LIMITED` | yes |
| HTTP 503 | `TransportException`, `UNAVAILABLE` | yes |
| Another HTTP status | `TransportException`, `HTTP_ERROR` | yes for 5xx, no otherwise |
| JSON-RPC errors such as -32700 or -32601 | `TransportException`, `RPC_ERROR` | no (yes with HTTP 5xx) |
| The timeout ran out | `TransportException`, `TIMEOUT` | yes |
| Network failure | `TransportException`, `NETWORK_ERROR` | yes |
| A redirect | `TransportException`, `REDIRECT` | no |
| An answer over the size cap | `TransportException`, `RESPONSE_TOO_LARGE` | no |
| Bad JSON, no result object, no answer (HTTP 202) | `TransportException`, `INVALID_RESPONSE` | no |
| Your `CancellationToken` was cancelled | `OperationCanceledException` (not an `OboTravelException`) | yours to decide |
| A null request, an empty tool name, a disposed client | `ArgumentNullException`, `ArgumentException`, `ObjectDisposedException`; nothing was sent | no |
| Settings that are not valid (see the key below) | `ArgumentException` from the constructor; nothing was sent | no |

The limits count per IP address: all requests together and, separately, the live price tools, each per minute and per day; some live tools count as more than one call. The tool reference linked above has the figures. A personal key, created by a signed-in user on the website's developer page, makes the limits count per key instead.

The client never calls again by itself and never waits. When an error is retryable, deciding whether and when to call again is up to you; `RetryAfter` carries the server's hint when it sent one.

## The personal key

The key is optional. It is taken only from `OboTravelOptions.ApiKey`, which can be set but not read back from outside the library, and sent as the `X-OBO-Key` header. `ToString()` of the options and the client shows only `ApiKey = set` or `ApiKey = none`. No exception contains it: network failures get a fixed text with the exception type name (such as `could not reach the server (HttpRequestException)`) and never an `InnerException`, and a server that repeats the key in a message, a suggested action, `Details` or JSON-RPC `data` gets `[hidden]` in its place. The constructor throws `ArgumentException` when the base URL is plain http to anything other than localhost, 127.0.0.1 or ::1, and when the key holds anything but printable ASCII characters (letters, digits, signs and spaces), such as a line break left at its end; the message never repeats the key. Redirects are never followed, so the header is never sent to another address. The library never reads a key from a file or the environment.

## What this does not do

- This client has no booking, payment or account function. Booking happens on the website, [One Booking Online](https://onebookingonline.com), through the links in each result.
- No automatic retries, no waiting, no loops over dates or pages, no caching in the client (only the WeekendsApi sample keeps answers in memory).
- It does not read keys or settings from files or the environment.

## Development

The official .NET SDK images are all you need:

```bash
docker run --rm -v "$PWD":/w -w /w mcr.microsoft.com/dotnet/sdk:9.0 \
  bash -c 'dotnet restore --locked-mode && dotnet build -c Release --no-restore && dotnet test -c Release --no-build'
```

The projects target `net8.0` and `net9.0`. A .NET 8 SDK cannot build `net9.0`, so under it every project targets `net8.0` only (see `Directory.Build.targets`) and restores against `packages.net8.lock.json`; the .NET 9 SDK uses `packages.lock.json`. Package versions are pinned exactly; after changing one, run `dotnet restore` under both SDKs to refresh both lock files. CI runs the tests in the `mcr.microsoft.com/dotnet/sdk:8.0` and `mcr.microsoft.com/dotnet/sdk:9.0` images.

`samples/WeekendsApi` targets `net8.0` only and runs on .NET 8 or newer.

The tests start a mock MCP server on 127.0.0.1 that answers from invented fixtures in `tests/OboTravel.Tests/fixtures`; they never reach the real server. `samples/LiveSearch` makes one real live price search: it is compiled by the build, and run by hand only.

## Licence

MIT. See `LICENSE`.
