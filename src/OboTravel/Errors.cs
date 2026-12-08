using System.Text.Json;

namespace OneBookingOnline.OboTravel;

/// <summary>The error codes of the server and of this client.</summary>
public static class ErrorCodes
{
    // Tool errors the server documents. Not retryable:

    /// <summary>An argument is missing or not valid.</summary>
    public const string InvalidInput = "INVALID_INPUT";
    /// <summary>The dates are not valid (format, order, past, or more than 30 nights).</summary>
    public const string InvalidDates = "INVALID_DATES";
    /// <summary>The occupancy is not valid.</summary>
    public const string InvalidOccupancy = "INVALID_OCCUPANCY";
    /// <summary>No destination matches.</summary>
    public const string DestinationNotFound = "DESTINATION_NOT_FOUND";
    /// <summary>More than one destination matches; pick one with search_destinations.</summary>
    public const string DestinationAmbiguous = "DESTINATION_AMBIGUOUS";
    /// <summary>No hotel has this id.</summary>
    public const string HotelNotFound = "HOTEL_NOT_FOUND";
    /// <summary>The currency is not supported.</summary>
    public const string UnsupportedCurrency = "UNSUPPORTED_CURRENCY";

    // Retryable:

    /// <summary>No rooms for this stay right now.</summary>
    public const string NoAvailability = "NO_AVAILABILITY";
    /// <summary>The price search took too long.</summary>
    public const string UpstreamTimeout = "UPSTREAM_TIMEOUT";
    /// <summary>The price search failed.</summary>
    public const string UpstreamError = "UPSTREAM_ERROR";
    /// <summary>A limit was reached. Also a <see cref="TransportException"/> code for a limit hit on a method other than tools/call, or a plain HTTP 429.</summary>
    public const string RateLimited = "RATE_LIMITED";
    /// <summary>The offer id expired; fetch the offers again.</summary>
    public const string OfferExpired = "OFFER_EXPIRED";
    /// <summary>The price changed since the search.</summary>
    public const string PriceChanged = "PRICE_CHANGED";
    /// <summary>The call needed more work than one call may use.</summary>
    public const string ToolBudgetExceeded = "TOOL_BUDGET_EXCEEDED";
    /// <summary>An internal error of the server.</summary>
    public const string Internal = "INTERNAL";
    /// <summary>The offer is no longer available; fetch the offers again.</summary>
    public const string OfferNotAvailable = "OFFER_NOT_AVAILABLE";

    /// <summary>A tool error that carried no code at all.</summary>
    public const string UnknownError = "UNKNOWN_ERROR";

    // Codes of a TransportException.

    /// <summary>HTTP 401: the server did not accept the personal key.</summary>
    public const string InvalidApiKey = "INVALID_API_KEY";
    /// <summary>HTTP 503: the server is unavailable.</summary>
    public const string Unavailable = "UNAVAILABLE";
    /// <summary>The call took longer than the timeout.</summary>
    public const string Timeout = "TIMEOUT";
    /// <summary>The server could not be reached, or the connection failed.</summary>
    public const string NetworkError = "NETWORK_ERROR";
    /// <summary>The server answered with a redirect, which is never followed.</summary>
    public const string Redirect = "REDIRECT";
    /// <summary>The answer is larger than the size cap.</summary>
    public const string ResponseTooLarge = "RESPONSE_TOO_LARGE";
    /// <summary>The answer is not valid JSON or not a JSON-RPC result.</summary>
    public const string InvalidResponse = "INVALID_RESPONSE";
    /// <summary>Another HTTP status that is not a success.</summary>
    public const string HttpError = "HTTP_ERROR";
    /// <summary>A JSON-RPC error such as -32700 or -32601.</summary>
    public const string RpcError = "RPC_ERROR";

    private static readonly HashSet<string> Retryable =
    [
        NoAvailability, UpstreamTimeout, UpstreamError, RateLimited, OfferExpired,
        PriceChanged, ToolBudgetExceeded, Internal, OfferNotAvailable,
    ];

    /// <summary>
    /// True when a documented tool error code usually means a later call may succeed.
    /// Unknown codes give false.
    /// </summary>
    /// <param name="code">An error code.</param>
    public static bool IsRetryable(string code) => Retryable.Contains(code);
}

/// <summary>
/// Every failure of a call. Nothing in this library calls again by itself: when
/// <see cref="IsRetryable"/> is true, deciding whether and when to call again is yours,
/// and <see cref="RetryAfter"/> carries the server's hint when it sent one.
/// </summary>
/// <remarks>
/// The message never contains the personal key, and there is never an
/// <see cref="Exception.InnerException"/>: transport failures get a fixed text.
/// </remarks>
public abstract class OboTravelException : Exception
{
    private protected OboTravelException(string message) : base(message)
    {
    }

    /// <summary>A code of <see cref="ErrorCodes"/>, or a code the server sent that this library does not know yet.</summary>
    public abstract string Code { get; }

    /// <summary>True when a later call may succeed.</summary>
    public abstract bool IsRetryable { get; }

    /// <summary>The server's hint how long to wait before calling again, or null.</summary>
    public abstract TimeSpan? RetryAfter { get; }

    /// <summary>The HTTP status, or null when there was no answer or the call answered normally.</summary>
    public abstract int? Status { get; }

    /// <summary>The JSON-RPC error code, or null when the server sent none.</summary>
    public abstract int? RpcCode { get; }

    /// <summary>What the server suggests doing next, or null.</summary>
    public abstract string? SuggestedAction { get; }

    /// <summary>The <c>details</c> (tool errors) or <c>data</c> (JSON-RPC errors) object; an empty object when none was sent.</summary>
    public abstract JsonElement Details { get; }

    /// <summary>The correlation id of the answer; quote it when you report a problem.</summary>
    public abstract string? CorrelationId { get; }
}

/// <summary>A tool answered with <c>isError: true</c>. A code this library does not know still arrives here.</summary>
public sealed class ToolException : OboTravelException
{
    internal ToolException(
        string code,
        string message,
        bool isRetryable,
        string? suggestedAction,
        JsonElement details,
        string? correlationId,
        TimeSpan? retryAfter)
        : base($"tool error {code}: {message}")
    {
        Code = code;
        IsRetryable = isRetryable;
        SuggestedAction = suggestedAction;
        Details = details;
        CorrelationId = correlationId;
        RetryAfter = retryAfter;
    }

    /// <inheritdoc />
    public override string Code { get; }

    /// <inheritdoc />
    public override bool IsRetryable { get; }

    /// <inheritdoc />
    public override TimeSpan? RetryAfter { get; }

    /// <summary>Always null: a tool error arrives with HTTP 200.</summary>
    public override int? Status => null;

    /// <summary>Always null: a tool error is not a JSON-RPC error.</summary>
    public override int? RpcCode => null;

    /// <inheritdoc />
    public override string? SuggestedAction { get; }

    /// <inheritdoc />
    public override JsonElement Details { get; }

    /// <inheritdoc />
    public override string? CorrelationId { get; }
}

/// <summary>An HTTP, network, JSON or JSON-RPC level failure.</summary>
public sealed class TransportException : OboTravelException
{
    internal TransportException(
        string code,
        string message,
        bool isRetryable = false,
        int? status = null,
        int? rpcCode = null,
        TimeSpan? retryAfter = null,
        JsonElement? details = null)
        : base($"{code}: {message}")
    {
        Code = code;
        IsRetryable = isRetryable;
        Status = status;
        RpcCode = rpcCode;
        RetryAfter = retryAfter;
        Details = details ?? Wire.EmptyObject;
    }

    /// <inheritdoc />
    public override string Code { get; }

    /// <inheritdoc />
    public override bool IsRetryable { get; }

    /// <inheritdoc />
    public override TimeSpan? RetryAfter { get; }

    /// <inheritdoc />
    public override int? Status { get; }

    /// <inheritdoc />
    public override int? RpcCode { get; }

    /// <summary>Always null for a transport failure.</summary>
    public override string? SuggestedAction => null;

    /// <inheritdoc />
    public override JsonElement Details { get; }

    /// <summary>Always null for a transport failure.</summary>
    public override string? CorrelationId => null;
}
