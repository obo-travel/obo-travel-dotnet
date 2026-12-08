using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OneBookingOnline.OboTravel;

/// <summary>
/// A client of the OBO Travel public MCP server: read only hotel search.
/// </summary>
/// <remarks>
/// <para>
/// Every method sends exactly one HTTP request: nothing is sent twice, nothing waits,
/// nothing loops over dates or pages. Redirects are never followed (a 3xx is a
/// <see cref="TransportException"/>), answers are capped at
/// <see cref="OboTravelOptions.MaxResponseBytes"/>, and <see cref="OboTravelOptions.Timeout"/>
/// bounds the whole call, from sending to the last byte of the answer. A client is safe
/// for concurrent use; build one and keep it.
/// </para>
/// <para>
/// Results carry links to the website (<c>BookingUrl</c>, <c>HotelUrl</c>, <c>SearchUrl</c>,
/// <c>PlannerUrl</c>): pass them on exactly as received.
/// </para>
/// </remarks>
public sealed class OboTravelClient : IDisposable
{
    private static readonly MediaTypeWithQualityHeaderValue JsonMediaType = new("application/json");

    private readonly OboTravelOptions _options;
    private readonly Uri _endpoint;
    private readonly HttpClient _http;
    private long _lastId;
    private volatile bool _disposed;

    /// <summary>A client of the public endpoint with the default settings.</summary>
    public OboTravelClient()
        : this(new OboTravelOptions())
    {
    }

    /// <summary>
    /// A client with its own <see cref="SocketsHttpHandler"/>: redirects off
    /// (<c>AllowAutoRedirect = false</c>), no cookies (<c>UseCookies = false</c>), the system proxy.
    /// </summary>
    /// <param name="options">The settings.</param>
    /// <exception cref="ArgumentException">A setting is not valid; the text never repeats the key.</exception>
    public OboTravelClient(OboTravelOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _endpoint = options.Validate();
        _options = options;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = options.Timeout,
        };
        _http = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>
    /// A client that sends through <paramref name="handler"/>, for a proxy, logging or tests.
    /// </summary>
    /// <remarks>
    /// The handler's own redirect, cookie and proxy settings then apply. A handler that follows
    /// redirects is refused: an <see cref="HttpClientHandler"/> or <see cref="SocketsHttpHandler"/>
    /// (also inside a chain of <see cref="DelegatingHandler"/>) must have
    /// <c>AllowAutoRedirect = false</c>. Even so, every 3xx that reaches the client is an error.
    /// The client does not dispose the handler: you do, after the client.
    /// </remarks>
    /// <param name="options">The settings.</param>
    /// <param name="handler">The handler that sends the requests.</param>
    /// <exception cref="ArgumentException">A setting is not valid, or the handler follows redirects.</exception>
    public OboTravelClient(OboTravelOptions options, HttpMessageHandler handler)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(handler);
        _endpoint = options.Validate();
        _options = options;
        for (var h = handler; h is not null; h = (h as DelegatingHandler)?.InnerHandler)
        {
            if (h is HttpClientHandler { AllowAutoRedirect: true } or SocketsHttpHandler { AllowAutoRedirect: true })
            {
                throw new ArgumentException(
                    "the handler follows redirects: set AllowAutoRedirect to false", nameof(handler));
            }
        }

        _http = new HttpClient(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>The MCP endpoint.</summary>
    public string BaseUrl => _options.BaseUrl;

    /// <summary>True when a personal key is set. The key itself is never exposed.</summary>
    public bool HasApiKey => _options.HasApiKey;

    /// <summary>What <see cref="GetBookingLinkAsync"/> sends when the request has no source context; null for none.</summary>
    public string? SourceContext => _options.SourceContext;

    /// <summary>The endpoint and whether a key is set; never the key.</summary>
    public override string ToString() =>
        $"OboTravelClient {{ BaseUrl = {BaseUrl}, ApiKey = {(HasApiKey ? "set" : "none")} }}";

    /// <summary>Releases the connections. A handler passed to the constructor is not disposed.</summary>
    public void Dispose()
    {
        _disposed = true;
        _http.Dispose();
    }

    // -----------------------------------------------------------------------
    // Protocol methods
    // -----------------------------------------------------------------------

    /// <summary>The optional MCP handshake. The server is stateless, so the tools work without it.</summary>
    /// <param name="protocolVersion">A protocol version; null asks for the newest.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task<InitializeResult> InitializeAsync(string? protocolVersion = null, CancellationToken cancellationToken = default)
    {
        var parameters = new JsonObject
        {
            ["protocolVersion"] = protocolVersion ?? OboTravelDefaults.ProtocolVersions[0],
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "obo-travel-csharp", ["version"] = OboTravelDefaults.Version },
        };
        var reply = await RpcAsync("initialize", parameters, cancellationToken).ConfigureAwait(false);
        return ReadResult<InitializeResult>(reply.Result);
    }

    /// <summary>Checks that the server answers. It does not count against the limits.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task PingAsync(CancellationToken cancellationToken = default) =>
        await RpcAsync("ping", null, cancellationToken).ConfigureAwait(false);

    /// <summary>The server's own tool list, each tool with its input schema.</summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task<IReadOnlyList<ServerTool>> ListToolsAsync(CancellationToken cancellationToken = default)
    {
        var reply = await RpcAsync("tools/list", null, cancellationToken).ConfigureAwait(false);
        if (!reply.Result.TryGetProperty("tools", out var tools) || tools.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return tools.EnumerateArray()
            .Where(t => t.ValueKind == JsonValueKind.Object)
            .Select(ReadResult<ServerTool>)
            .Where(t => !string.IsNullOrEmpty(t.Name))
            .ToList();
    }

    /// <summary>
    /// Calls any tool by name with the arguments as given (they are copied, not changed).
    /// </summary>
    /// <param name="name">The wire name of the tool, such as <c>get_trip_ideas</c>.</param>
    /// <param name="arguments">The arguments; null sends <c>{}</c>.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <exception cref="ToolException">The tool answered with <c>isError: true</c>.</exception>
    /// <exception cref="TransportException">An HTTP, network, JSON or JSON-RPC level failure.</exception>
    public async Task<ToolResult> CallToolAsync(string name, JsonObject? arguments = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var parameters = new JsonObject
        {
            ["name"] = name,
            ["arguments"] = arguments?.DeepClone() ?? new JsonObject(),
        };
        var reply = await RpcAsync("tools/call", parameters, cancellationToken).ConfigureAwait(false);
        var result = reply.Result;

        var text = new StringBuilder();
        if (result.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (var part in content.EnumerateArray())
            {
                if (part.ValueKind == JsonValueKind.Object && StringOf(part, "type") == "text" && StringOf(part, "text") is { } t)
                {
                    text.Append(text.Length > 0 ? "\n" : "").Append(t);
                }
            }
        }

        var structured = result.TryGetProperty("structuredContent", out var sc) && sc.ValueKind == JsonValueKind.Object
            ? sc
            : ObjectFromText(text.ToString()) ?? Wire.EmptyObject;
        var correlationId = result.TryGetProperty("_meta", out var meta) && meta.ValueKind == JsonValueKind.Object
            ? StringOf(meta, "correlation_id")
            : null;
        if (result.TryGetProperty("isError", out var isError) && isError.ValueKind == JsonValueKind.True)
        {
            throw ToolError(structured, correlationId, reply.RetryAfter);
        }

        return new ToolResult(name, structured, text.ToString(), correlationId, result);
    }

    // -----------------------------------------------------------------------
    // Catalogue tools: they answer from data the site already holds
    // -----------------------------------------------------------------------

    /// <summary>
    /// Finds places by name or point, each with a destination id. Without a query it lists
    /// covered cities. A landmark lookup can count as one live call.
    /// </summary>
    /// <param name="request">The arguments; null for none.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task<DestinationSearch> SearchDestinationsAsync(SearchDestinationsRequest? request = null, CancellationToken cancellationToken = default)
    {
        var result = await CallToolAsync("search_destinations", Wire.Arguments(request ?? new()), cancellationToken).ConfigureAwait(false);
        var structured = result.Structured;
        var shaped = structured;
        // Without a query the server lists covered cities under "destinations".
        if (!structured.TryGetProperty("candidates", out _) &&
            structured.TryGetProperty("destinations", out var destinations) && destinations.ValueKind == JsonValueKind.Array)
        {
            var copy = JsonNode.Parse(structured.GetRawText())!.AsObject();
            copy["candidates"] = copy["destinations"]!.DeepClone();
            shaped = JsonSerializer.SerializeToElement(copy);
        }

        var search = (DestinationSearch)Tolerant.Read(typeof(DestinationSearch), shaped);
        search.Raw = structured;
        return search;
    }

    /// <summary>The static details of one hotel.</summary>
    /// <param name="request">The arguments.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task<HotelDetails> GetHotelDetailsAsync(GetHotelDetailsRequest request, CancellationToken cancellationToken = default) =>
        ToolAsync<HotelDetails>("get_hotel_details", request, cancellationToken);

    /// <summary>Destination ideas for a theme; without one, the themes.</summary>
    /// <param name="request">The arguments; null for none.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task<TripIdeas> GetTripIdeasAsync(GetTripIdeasRequest? request = null, CancellationToken cancellationToken = default) =>
        ToolAsync<TripIdeas>("get_trip_ideas", request ?? new(), cancellationToken);

    /// <summary>The hotels of one brand with from prices.</summary>
    /// <param name="request">The arguments.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task<BrandHotels> ListBrandHotelsAsync(ListBrandHotelsRequest request, CancellationToken cancellationToken = default) =>
        ToolAsync<BrandHotels>("list_brand_hotels", request, cancellationToken);

    /// <summary>
    /// The lowest priced upcoming weekends of a place. The totals are indicative, from tracked
    /// prices: confirm them with <see cref="SearchHotelsAsync"/>.
    /// </summary>
    /// <param name="request">The arguments; null for none.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task<WeekendSearch> FindCheapestWeekendsAsync(FindCheapestWeekendsRequest? request = null, CancellationToken cancellationToken = default) =>
        ToolAsync<WeekendSearch>("find_cheapest_weekends", request ?? new(), cancellationToken);

    /// <summary>
    /// A link to book on the website; pass it on exactly as received. When the request has no
    /// source context, the client's <see cref="OboTravelOptions.SourceContext"/> is sent
    /// (<c>github-csharp</c> unless changed); an empty string sends none.
    /// </summary>
    /// <param name="request">The arguments; null for none.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task<BookingLink> GetBookingLinkAsync(GetBookingLinkRequest? request = null, CancellationToken cancellationToken = default)
    {
        request ??= new();
        var context = request.SourceContext ?? _options.SourceContext;
        return ToolAsync<BookingLink>(
            "get_booking_link",
            request with { SourceContext = string.IsNullOrEmpty(context) ? null : context },
            cancellationToken);
    }

    // -----------------------------------------------------------------------
    // Live tools: each call runs a live price search and counts against the
    // live limits
    // -----------------------------------------------------------------------

    /// <summary>
    /// A live hotel search. One page per call: for the next page call it again yourself with
    /// <c>Offset = result.NextOffset</c> while that is not null.
    /// </summary>
    /// <param name="request">The arguments.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task<HotelSearch> SearchHotelsAsync(SearchHotelsRequest request, CancellationToken cancellationToken = default) =>
        ToolAsync<HotelSearch>("search_hotels", request, cancellationToken);

    /// <summary>The live room offers of one hotel. Offer ids expire after about 30 minutes.</summary>
    /// <param name="request">The arguments.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task<HotelOffers> GetHotelOffersAsync(GetHotelOffersRequest request, CancellationToken cancellationToken = default) =>
        ToolAsync<HotelOffers>("get_hotel_offers", request, cancellationToken);

    /// <summary>Checks one offer live: confirmed price, cancellation and payment terms.</summary>
    /// <param name="request">The arguments.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task<OfferPolicies> GetOfferPoliciesAsync(GetOfferPoliciesRequest request, CancellationToken cancellationToken = default) =>
        ToolAsync<OfferPolicies>("get_offer_policies", request, cancellationToken);

    /// <summary>Live nightly prices of one hotel.</summary>
    /// <param name="request">The arguments.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task<PriceCalendar> GetPriceCalendarAsync(GetPriceCalendarRequest request, CancellationToken cancellationToken = default) =>
        ToolAsync<PriceCalendar>("get_price_calendar", request, cancellationToken);

    /// <summary>Low priced short stays coming up in a place.</summary>
    /// <param name="request">The arguments.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task<DealSearch> FindDealsAsync(FindDealsRequest request, CancellationToken cancellationToken = default) =>
        ToolAsync<DealSearch>("find_deals", request, cancellationToken);

    /// <summary>Stays that fit a total budget for the whole stay.</summary>
    /// <param name="request">The arguments.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task<TripPlan> PlanTripsAsync(PlanTripsRequest request, CancellationToken cancellationToken = default) =>
        ToolAsync<TripPlan>("plan_trips", request, cancellationToken);

    /// <summary>Compares 2 to 4 hotels for the same stay.</summary>
    /// <param name="request">The arguments.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task<HotelComparison> CompareHotelsAsync(CompareHotelsRequest request, CancellationToken cancellationToken = default) =>
        ToolAsync<HotelComparison>("compare_hotels", request, cancellationToken);

    /// <summary>The lowest priced dates inside a window, for a hotel or a destination.</summary>
    /// <param name="request">The arguments.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    public Task<FlexibleDates> SearchFlexibleDatesAsync(SearchFlexibleDatesRequest request, CancellationToken cancellationToken = default) =>
        ToolAsync<FlexibleDates>("search_flexible_dates", request, cancellationToken);

    // -----------------------------------------------------------------------
    // Plumbing
    // -----------------------------------------------------------------------

    private async Task<T> ToolAsync<T>(string name, object request, CancellationToken cancellationToken)
        where T : OboResult
    {
        ArgumentNullException.ThrowIfNull(request);
        var result = await CallToolAsync(name, Wire.Arguments(request), cancellationToken).ConfigureAwait(false);
        return ReadResult<T>(result.Structured);
    }

    private static T ReadResult<T>(JsonElement element)
        where T : OboResult
    {
        var result = (T)Tolerant.Read(typeof(T), element);
        result.Raw = element;
        return result;
    }

    private readonly record struct Reply(JsonElement Result, TimeSpan? RetryAfter);

    private readonly record struct Answer(int Status, byte[] Body, TimeSpan? RetryAfter);

    /// <summary>Sends one JSON-RPC request and returns its result object.</summary>
    private async Task<Reply> RpcAsync(string method, JsonObject? parameters, CancellationToken cancellationToken)
    {
        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = Interlocked.Increment(ref _lastId),
            ["method"] = method,
        };
        if (parameters is not null)
        {
            message["params"] = parameters;
        }

        var answer = await PostAsync(JsonSerializer.SerializeToUtf8Bytes(message), cancellationToken).ConfigureAwait(false);
        var payload = ParseObject(answer.Body, answer.Status, required: true)
            ?? throw new TransportException(ErrorCodes.InvalidResponse, "the server sent no answer to a request", status: answer.Status);
        if (payload.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
        {
            throw RpcError(error, null, answer.RetryAfter);
        }

        if (!payload.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object)
        {
            throw new TransportException(ErrorCodes.InvalidResponse, "the server answer has no result object", status: answer.Status);
        }

        return new Reply(result, answer.RetryAfter);
    }

    /// <summary>
    /// One HTTP request. Every failure becomes a <see cref="TransportException"/> with a fixed
    /// text and no inner exception; a cancellation by the caller stays an
    /// <see cref="OperationCanceledException"/>.
    /// </summary>
    private async Task<Answer> PostAsync(byte[] body, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Accept.Add(JsonMediaType);
        if (_options.UserAgent is { } userAgent)
        {
            request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        }

        if (_options.HasApiKey)
        {
            request.Headers.TryAddWithoutValidation("X-OBO-Key", _options.ApiKey);
        }

        // The timeout bounds the whole call: sending, the headers and every read of the body.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_options.Timeout);
        try
        {
            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                .ConfigureAwait(false);
            var status = (int)response.StatusCode;
            var retryAfter = RetryAfterOf(response);
            if (status is >= 300 and <= 399)
            {
                throw new TransportException(
                    ErrorCodes.Redirect,
                    $"the server answered with a redirect (HTTP {status}); redirects are not followed",
                    status: status);
            }

            if (status == 401)
            {
                throw new TransportException(
                    ErrorCodes.InvalidApiKey, "the server did not accept the API key (HTTP 401)", status: status);
            }

            var data = await ReadCappedAsync(response, status, deadline.Token).ConfigureAwait(false);
            if (status is < 200 or > 299)
            {
                throw HttpError(status, data, retryAfter);
            }

            return new Answer(status, data, retryAfter);
        }
        catch (OboTravelException)
        {
            throw;
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("the call was cancelled", null, cancellationToken);
        }
        catch (Exception) when (deadline.IsCancellationRequested)
        {
            throw new TransportException(ErrorCodes.Timeout, "the request timed out", isRetryable: true);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // The underlying message is dropped on purpose: it can repeat request details.
            throw new TransportException(
                ErrorCodes.NetworkError, $"could not reach the server ({e.GetType().Name})", isRetryable: true);
        }
    }

    /// <summary>Reads the body: a declared length over the cap fails at once, else at most cap plus one byte is read.</summary>
    private async Task<byte[]> ReadCappedAsync(HttpResponseMessage response, int status, CancellationToken cancellationToken)
    {
        var max = _options.MaxResponseBytes;
        if (response.Content.Headers.ContentLength > max)
        {
            throw TooLarge(status);
        }

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            long total = 0;
            while (true)
            {
                var room = (int)Math.Min(chunk.Length, max + 1 - total);
                var n = await stream.ReadAsync(chunk.AsMemory(0, room), cancellationToken).ConfigureAwait(false);
                if (n == 0)
                {
                    break;
                }

                total += n;
                if (total > max)
                {
                    throw TooLarge(status);
                }

                buffer.Write(chunk, 0, n);
            }

            return buffer.ToArray();
        }
    }

    private TransportException TooLarge(int status) => new(
        ErrorCodes.ResponseTooLarge, $"the server answer is larger than {_options.MaxResponseBytes} bytes", status: status);

    private static TimeSpan? RetryAfterOf(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Retry-After", out var values) ? Seconds(values.FirstOrDefault()) : null;

    /// <summary>Hides the key, should a server ever repeat it in a message.</summary>
    private string? Hide(string? text) =>
        text is not null && _options.HasApiKey ? text.Replace(_options.ApiKey!, "[hidden]", StringComparison.Ordinal) : text;

    /// <summary>The same JSON with the key replaced by [hidden] in every string value, should a server repeat it.</summary>
    private JsonElement HideIn(JsonElement element)
    {
        // Rebuilt on every error with a key set: the raw text may escape characters of the key.
        if (!_options.HasApiKey)
        {
            return element;
        }

        var node = JsonNode.Parse(element.GetRawText());
        HideIn(node);
        using var document = JsonDocument.Parse(node?.ToJsonString() ?? "{}");
        return document.RootElement.Clone();
    }

    /// <summary>Replaces the key in every string value, in place; only replaced strings are assigned back.</summary>
    private void HideIn(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var name in obj.Select(p => p.Key).ToList())
                {
                    if (IsString(obj[name], out var text))
                    {
                        obj[name] = JsonValue.Create(Hide(text));
                    }
                    else
                    {
                        HideIn(obj[name]);
                    }
                }

                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    if (IsString(array[i], out var text))
                    {
                        array[i] = JsonValue.Create(Hide(text));
                    }
                    else
                    {
                        HideIn(array[i]);
                    }
                }

                break;
        }
    }

    private static bool IsString(JsonNode? node, out string text)
    {
        if (node is JsonValue value && value.GetValueKind() == JsonValueKind.String && value.TryGetValue<string>(out var s))
        {
            text = s;
            return true;
        }

        text = "";
        return false;
    }

    private static JsonElement? ParseObject(byte[] body, int status, bool required)
    {
        if (status == 202 || body.All(b => b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
        {
            return null;
        }

        try
        {
            var element = JsonSerializer.Deserialize<JsonElement>(body);
            if (element.ValueKind == JsonValueKind.Object)
            {
                return element;
            }
        }
        catch (JsonException)
        {
        }

        if (!required)
        {
            return null;
        }

        throw new TransportException(ErrorCodes.InvalidResponse, "the server answered with invalid JSON", status: status);
    }

    private static JsonElement? ObjectFromText(string text)
    {
        try
        {
            var element = JsonSerializer.Deserialize<JsonElement>(text);
            return element.ValueKind == JsonValueKind.Object ? element : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private ToolException ToolError(JsonElement structured, string? correlationId, TimeSpan? retryAfterHeader)
    {
        var error = structured.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object ? e : Wire.EmptyObject;
        var code = StringOf(error, "code") is { Length: > 0 } c ? c : ErrorCodes.UnknownError;
        var details = error.TryGetProperty("details", out var d) && d.ValueKind == JsonValueKind.Object ? d : Wire.EmptyObject;
        var retryable = error.TryGetProperty("retryable", out var r) && r.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? r.GetBoolean()
            : ErrorCodes.IsRetryable(code);
        return new ToolException(
            code,
            Hide(StringOf(error, "message") is { Length: > 0 } m ? m : "the tool returned an error")!,
            retryable,
            Hide(StringOf(error, "suggested_action")),
            HideIn(details),
            correlationId,
            Seconds(details, "retry_after_seconds") ?? retryAfterHeader);
    }

    private TransportException RpcError(JsonElement error, int? status, TimeSpan? retryAfterHeader)
    {
        int? rpcCode = error.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n)
            ? n
            : null;
        var message = Hide(StringOf(error, "message") is { Length: > 0 } m ? m : "JSON-RPC error")!;
        var data = HideIn(error.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d : Wire.EmptyObject);
        var retryAfter = Seconds(data, "retry_after_seconds") ?? retryAfterHeader;
        var code = StringOf(data, "code") is { Length: > 0 } dc ? dc : null;
        return code == ErrorCodes.RateLimited
            ? new TransportException(code, message, true, status, rpcCode, retryAfter, data)
            : new TransportException(code ?? ErrorCodes.RpcError, message, (status ?? 0) >= 500, status, rpcCode, retryAfter, data);
    }

    /// <summary>A non 2xx answer. Its body counts as JSON-RPC only with a "jsonrpc" member or an integer error code.</summary>
    private TransportException HttpError(int status, byte[] body, TimeSpan? retryAfter)
    {
        if (ParseObject(body, status, required: false) is { } payload &&
            payload.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
        {
            var integerCode = error.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt64(out _);
            if (payload.TryGetProperty("jsonrpc", out _) || integerCode)
            {
                return RpcError(error, status, retryAfter);
            }
        }

        return status switch
        {
            503 => new TransportException(ErrorCodes.Unavailable, "the server is unavailable (HTTP 503)", true, status, retryAfter: retryAfter),
            429 => new TransportException(ErrorCodes.RateLimited, "too many requests (HTTP 429)", true, status, retryAfter: retryAfter),
            _ => new TransportException(ErrorCodes.HttpError, $"HTTP {status} from the server", status >= 500, status, retryAfter: retryAfter),
        };
    }

    private static string? StringOf(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Whole seconds from a JSON number or a numeric string.</summary>
    private static TimeSpan? Seconds(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDouble(out var d) => Seconds(d),
            JsonValueKind.String => Seconds(value.GetString()),
            _ => null,
        };
    }

    private static TimeSpan? Seconds(string? text) =>
        long.TryParse(text?.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? Seconds(n)
            : null;

    private static TimeSpan? Seconds(double value) =>
        value is >= 0 and <= 1_000_000_000 ? TimeSpan.FromSeconds(Math.Floor(value)) : null;
}
