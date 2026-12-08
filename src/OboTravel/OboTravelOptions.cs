namespace OneBookingOnline.OboTravel;

/// <summary>
/// Settings of an <see cref="OboTravelClient"/>. The client checks them when it is built
/// and throws <see cref="ArgumentException"/> with a fixed text when one is not valid.
/// </summary>
/// <remarks>
/// The optional personal key is sent as the <c>X-OBO-Key</c> header. It can be set but not
/// read back from outside this library, <see cref="ToString"/> shows only whether one is set,
/// and no exception text contains it. A key is refused when <see cref="BaseUrl"/> is plain
/// http to a host other than localhost, 127.0.0.1 or ::1, and when it holds anything but
/// printable ASCII characters (letters, digits, signs and spaces), such as a line break left at the end.
/// </remarks>
public sealed class OboTravelOptions
{
    /// <summary>The MCP endpoint. Defaults to <see cref="OboTravelDefaults.BaseUrl"/>.</summary>
    public string BaseUrl { get; init; } = OboTravelDefaults.BaseUrl;

    /// <summary>
    /// The optional personal key, sent as the <c>X-OBO-Key</c> header. Null or empty sends none.
    /// It is write only: read <see cref="HasApiKey"/> to see whether one is set.
    /// </summary>
    public string? ApiKey { internal get; init; }

    /// <summary>True when a personal key is set. The key itself is never exposed.</summary>
    public bool HasApiKey => !string.IsNullOrEmpty(ApiKey);

    /// <summary>
    /// The time one call may take, from sending the request to the last byte of the answer.
    /// Defaults to 30 seconds.
    /// </summary>
    public TimeSpan Timeout { get; init; } = OboTravelDefaults.Timeout;

    /// <summary>
    /// The User-Agent header. Null sends no User-Agent header at all: <see cref="System.Net.Http.HttpClient"/>
    /// adds none of its own.
    /// </summary>
    public string? UserAgent { get; init; } = OboTravelDefaults.UserAgent;

    /// <summary>
    /// The <c>source_context</c> that <see cref="OboTravelClient.GetBookingLinkAsync"/> sends when the
    /// request has none. Null switches it off.
    /// </summary>
    public string? SourceContext { get; init; } = OboTravelDefaults.SourceContext;

    /// <summary>The largest answer the client reads, in bytes. Defaults to 8 MB.</summary>
    public long MaxResponseBytes { get; init; } = OboTravelDefaults.MaxResponseBytes;

    /// <summary>The settings without the key: only whether one is set.</summary>
    public override string ToString() =>
        $"OboTravelOptions {{ BaseUrl = {BaseUrl}, ApiKey = {(HasApiKey ? "set" : "none")}, Timeout = {Timeout}, " +
        $"UserAgent = {UserAgent}, SourceContext = {SourceContext}, MaxResponseBytes = {MaxResponseBytes} }}";

    /// <summary>Checks the settings and returns the endpoint. Every message is a fixed text.</summary>
    internal Uri Validate()
    {
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrEmpty(uri.Host))
        {
            throw new ArgumentException("the base URL must be an absolute http or https URL", nameof(BaseUrl));
        }

        if (HasApiKey)
        {
            if (uri.Scheme != Uri.UriSchemeHttps && !IsLoopback(uri.Host))
            {
                throw new ArgumentException(
                    "an API key needs an https base URL (plain http is allowed only for localhost, 127.0.0.1 and ::1)",
                    nameof(ApiKey));
            }

            if (!IsVisibleAscii(ApiKey!))
            {
                throw new ArgumentException(
                    "the API key may hold only printable ASCII characters (is there a line break at its end?)",
                    nameof(ApiKey));
            }
        }

        if (UserAgent is not null && !IsVisibleAscii(UserAgent))
        {
            throw new ArgumentException("the user agent may hold only printable ASCII characters", nameof(UserAgent));
        }

        if (Timeout <= TimeSpan.Zero || Timeout == System.Threading.Timeout.InfiniteTimeSpan ||
            Timeout.TotalMilliseconds > int.MaxValue)
        {
            throw new ArgumentException("the timeout must be positive and finite", nameof(Timeout));
        }

        if (MaxResponseBytes <= 0 || MaxResponseBytes > int.MaxValue)
        {
            throw new ArgumentException("the response size cap must be between 1 and 2147483647 bytes", nameof(MaxResponseBytes));
        }

        return uri;
    }

    private static bool IsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host is "127.0.0.1" or "::1" or "[::1]";

    private static bool IsVisibleAscii(string text)
    {
        foreach (var c in text)
        {
            if (c < ' ' || c > '~')
            {
                return false;
            }
        }

        return true;
    }
}
