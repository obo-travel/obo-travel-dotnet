using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using OneBookingOnline.OboTravel;

namespace OneBookingOnline.OboTravel.Samples.WeekendsApi;

/// <summary>One weekend in the answer.</summary>
/// <param name="CheckIn">Check-in date, YYYY-MM-DD.</param>
/// <param name="CheckOut">Check-out date, YYYY-MM-DD.</param>
/// <param name="Total">The indicative total as text, such as "180 USD", or null without a price.</param>
/// <param name="SearchUrl">The search link exactly as received.</param>
public sealed record WeekendItem(
    [property: JsonPropertyName("check_in")] string? CheckIn,
    [property: JsonPropertyName("check_out")] string? CheckOut,
    [property: JsonPropertyName("total")] string? Total,
    [property: JsonPropertyName("search_url")] string? SearchUrl);

/// <summary>GET /weekends/{city}: the lowest priced upcoming weekends of a city, cached per city.</summary>
public static class WeekendsEndpoint
{
    /// <summary>How long one city's answer is kept.</summary>
    public static readonly TimeSpan CacheTime = TimeSpan.FromHours(12);

    /// <summary>The most cities kept in memory at once.</summary>
    public const long MaxCachedCities = 1000;

    /// <summary>
    /// Answers from the cache, or makes two catalogue calls (search_destinations, then
    /// find_cheapest_weekends) and caches the answer. The totals are indicative, from
    /// tracked prices: confirm them with a live search on the website.
    /// </summary>
    /// <param name="city">The city as the caller wrote it.</param>
    /// <param name="client">The client.</param>
    /// <param name="cache">The memory cache.</param>
    /// <param name="serverWait">The one remembered "wait until" of the whole app.</param>
    /// <param name="cancellationToken">Cancelled when the caller goes away.</param>
    public static async Task<IResult> HandleAsync(
        string city, OboTravelClient client, IMemoryCache cache, ServerWait serverWait, CancellationToken cancellationToken)
    {
        var query = city.Trim();
        if (query.Length is < 2 or > 80)
        {
            return Results.Json(new { code = "INVALID_CITY" }, statusCode: StatusCodes.Status400BadRequest);
        }

        var key = "weekends:" + query.ToLower(CultureInfo.InvariantCulture);
        if (cache.TryGetValue(key, out IReadOnlyList<WeekendItem>? cached) && cached is not null)
        {
            return Results.Json(cached);
        }

        // The server asked us to wait: answer without calling it until that time has passed.
        if (serverWait.Remaining() is { } remaining)
        {
            return WaitResult(new { code = serverWait.Code, retryable = true }, remaining);
        }

        try
        {
            var found = await client.SearchDestinationsAsync(new() { Query = query, Limit = 5 }, cancellationToken);
            var place = found.Candidates.FirstOrDefault(c => c.Type == "city") ?? found.Candidates.FirstOrDefault();
            IReadOnlyList<WeekendItem> answer = [];
            if (place is not null)
            {
                var weekends = await client.FindCheapestWeekendsAsync(
                    place.DestinationId is { Length: > 0 } id ? new() { DestinationId = id } : new() { Destination = place.Name ?? query },
                    cancellationToken);
                answer = weekends.Weekends
                    .Select(w => new WeekendItem(w.CheckIn, w.CheckOut, w.Price?.ToString() is { Length: > 0 } t ? t : null, w.SearchUrl))
                    .ToList();
            }

            cache.Set(key, answer, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = CacheTime, Size = 1 });
            return Results.Json(answer);
        }
        catch (OboTravelException e)
        {
            return ErrorResult(e, serverWait);
        }
    }

    /// <summary>
    /// 503 with Retry-After when the error is retryable and the server sent a hint: the hint
    /// is remembered, and until it has passed every request that is not cached gets the same
    /// answer without a call. Any other error gets 502. Nothing sleeps, waits or retries.
    /// The body carries only the code: never the key, never the server's message.
    /// </summary>
    /// <param name="error">The error.</param>
    /// <param name="serverWait">The one remembered "wait until" of the whole app.</param>
    public static IResult ErrorResult(OboTravelException error, ServerWait serverWait)
    {
        var body = new { code = error.Code, retryable = error.IsRetryable };
        if (error.IsRetryable && error.RetryAfter is { } wait)
        {
            serverWait.WaitFor(wait, error.Code);
            return WaitResult(body, serverWait.Remaining() ?? wait);
        }

        return Results.Json(body, statusCode: StatusCodes.Status502BadGateway);
    }

    private static IResult WaitResult(object body, TimeSpan wait) =>
        new RetryAfterResult(Results.Json(body, statusCode: StatusCodes.Status503ServiceUnavailable), wait);

    private sealed class RetryAfterResult(IResult inner, TimeSpan wait) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            var seconds = Math.Max(1, (long)Math.Ceiling(wait.TotalSeconds));
            httpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
            return inner.ExecuteAsync(httpContext);
        }
    }
}

/// <summary>
/// One "wait until" time for the whole app, set when the server answers with a retryable
/// error and a wait hint. Thread safe; no timer: it is only read when a request comes in.
/// </summary>
/// <param name="clock">The clock; <see cref="TimeProvider.System"/> outside the tests.</param>
public sealed class ServerWait(TimeProvider clock)
{
    /// <summary>The longest wait remembered, whatever the hint says.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromHours(1);

    private readonly object _lock = new();
    private DateTimeOffset _until = DateTimeOffset.MinValue;
    private string _code = "RATE_LIMITED";

    /// <summary>The code of the error that set the wait.</summary>
    public string Code
    {
        get
        {
            lock (_lock)
            {
                return _code;
            }
        }
    }

    /// <summary>The time left to wait, or null when there is none.</summary>
    public TimeSpan? Remaining()
    {
        var now = clock.GetUtcNow();
        lock (_lock)
        {
            return _until > now ? _until - now : null;
        }
    }

    /// <summary>Remembers "wait until now plus the hint"; a later time already remembered is kept.</summary>
    /// <param name="wait">The server's hint.</param>
    /// <param name="code">The error code to answer with meanwhile.</param>
    public void WaitFor(TimeSpan wait, string code)
    {
        if (wait <= TimeSpan.Zero)
        {
            return;
        }

        var until = clock.GetUtcNow() + (wait < MaxWait ? wait : MaxWait);
        lock (_lock)
        {
            if (until > _until)
            {
                _until = until;
                _code = code;
            }
        }
    }
}
