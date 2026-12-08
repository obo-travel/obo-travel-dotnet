using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OneBookingOnline.OboTravel;

// The result records describe the fields known today. Each property is read
// from its snake case name (HotelId from hotel_id). Unknown fields are
// ignored, missing fields stay null (lists stay empty), a field whose JSON
// type changed stays null instead of failing the call, and every top level
// result keeps the structured answer as received in Raw. Read new server
// fields from there. Pass every link on exactly as received.

/// <summary>The base of every top level result.</summary>
public abstract record OboResult
{
    /// <summary>The structured answer exactly as received, including fields this library does not know.</summary>
    [JsonIgnore]
    public JsonElement Raw { get; internal set; }
}

/// <summary>What <see cref="OboTravelClient.CallToolAsync"/> returns.</summary>
public sealed record ToolResult
{
    internal ToolResult(string name, JsonElement structured, string text, string? correlationId, JsonElement raw)
    {
        Name = name;
        Structured = structured;
        Text = text;
        CorrelationId = correlationId;
        Raw = raw;
    }

    /// <summary>The tool name.</summary>
    public string Name { get; }

    /// <summary><c>result.structuredContent</c>, or the JSON object in the text content when that is missing, or <c>{}</c>.</summary>
    public JsonElement Structured { get; }

    /// <summary>The text content parts joined by line breaks.</summary>
    public string Text { get; }

    /// <summary><c>result._meta.correlation_id</c>; quote it when you report a problem.</summary>
    public string? CorrelationId { get; }

    /// <summary>The whole JSON-RPC result object.</summary>
    public JsonElement Raw { get; }

    /// <summary>
    /// Reads <see cref="Structured"/> as a type of your own with the same tolerance as the typed
    /// methods: each settable public property is read from its <see cref="JsonPropertyNameAttribute"/>
    /// or else its snake case name.
    /// </summary>
    /// <typeparam name="T">A class with a public parameterless constructor.</typeparam>
    public T Read<T>() where T : class => (T)Tolerant.Read(typeof(T), Structured);
}

/// <summary>One tool as tools/list describes it.</summary>
public sealed record ServerTool : OboResult
{
    /// <summary>The wire name of the tool.</summary>
    public string? Name { get; init; }

    /// <summary>What the tool does.</summary>
    public string? Description { get; init; }

    /// <summary>The JSON schema of its arguments.</summary>
    [JsonPropertyName("inputSchema")]
    public JsonElement? InputSchema { get; init; }
}

/// <summary>The name and version of the server.</summary>
public sealed record ServerInfo
{
    /// <summary>The server name.</summary>
    public string? Name { get; init; }

    /// <summary>The server version.</summary>
    public string? Version { get; init; }
}

/// <summary>What <see cref="OboTravelClient.InitializeAsync"/> returns.</summary>
public sealed record InitializeResult : OboResult
{
    /// <summary>The protocol version the server chose.</summary>
    [JsonPropertyName("protocolVersion")]
    public string? ProtocolVersion { get; init; }

    /// <summary>The server name and version.</summary>
    [JsonPropertyName("serverInfo")]
    public ServerInfo? ServerInfo { get; init; }

    /// <summary>The server's instructions for assistants.</summary>
    public string? Instructions { get; init; }

    /// <summary>The server's capabilities.</summary>
    public JsonElement? Capabilities { get; init; }
}

// ---------------------------------------------------------------------------
// Shared parts
// ---------------------------------------------------------------------------

/// <summary>An amount in a currency.</summary>
public sealed record Money
{
    /// <summary>The amount.</summary>
    public decimal? Amount { get; init; }

    /// <summary>The ISO 4217 currency code.</summary>
    public string? Currency { get; init; }

    /// <summary>Such as "300 USD", or "" without an amount.</summary>
    public override string ToString()
    {
        if (Amount is not { } amount)
        {
            return "";
        }

        var number = amount.ToString("0.############", CultureInfo.InvariantCulture);
        return string.IsNullOrEmpty(Currency) ? number : $"{number} {Currency}";
    }
}

/// <summary>A charge not in the total, such as a city tax paid at the property.</summary>
public sealed record ExtraCharge
{
    /// <summary>What the charge is.</summary>
    public string? Name { get; init; }

    /// <summary>The amount.</summary>
    public Money? Amount { get; init; }

    /// <summary>Where it is paid, such as property.</summary>
    public string? PayableAt { get; init; }
}

/// <summary>The price block used across results.</summary>
public sealed record Price
{
    /// <summary>The total of the stay.</summary>
    public Money? Total { get; init; }

    /// <summary>The price per night.</summary>
    public Money? Nightly { get; init; }

    /// <summary>The total in USD.</summary>
    public decimal? TotalUsd { get; init; }

    /// <summary>The price per night in USD.</summary>
    public decimal? NightlyUsd { get; init; }

    /// <summary>True, false, or null when unknown.</summary>
    public bool? TaxesIncluded { get; init; }

    /// <summary>True, false, or null when unknown.</summary>
    public bool? FeesIncluded { get; init; }

    /// <summary>Charges not in the total.</summary>
    public IReadOnlyList<ExtraCharge> ExtraCharges { get; init; } = [];

    /// <summary>What the total includes, in words.</summary>
    public string? InclusionsNote { get; init; }

    /// <summary>The total, such as "300 USD", or "" when there is none.</summary>
    public override string ToString() => Total?.ToString() ?? "";
}

/// <summary>How old a price is.</summary>
public sealed record Freshness
{
    /// <summary>When the price was quoted, or null.</summary>
    public string? QuotedAt { get; init; }

    /// <summary>Its age in seconds, or null.</summary>
    public double? AgeSeconds { get; init; }

    /// <summary>"live" or "cache".</summary>
    public string? Source { get; init; }
}

/// <summary>A guest rating.</summary>
public sealed record GuestRating
{
    /// <summary>The score.</summary>
    public double? Score { get; init; }

    /// <summary>The number of ratings.</summary>
    public int? Count { get; init; }
}

/// <summary>A hotel by id and name.</summary>
public sealed record HotelRef
{
    /// <summary>The hotel id; pass it back exactly as received.</summary>
    public string? HotelId { get; init; }

    /// <summary>The hotel name.</summary>
    public string? Name { get; init; }
}

/// <summary>One step of a cancellation fee schedule.</summary>
public sealed record Penalty
{
    /// <summary>From this date.</summary>
    public string? From { get; init; }

    /// <summary>The fee.</summary>
    public Money? Amount { get; init; }
}

/// <summary>The cancellation terms of an offer.</summary>
public sealed record Cancellation
{
    /// <summary>The kind, such as free_cancellation.</summary>
    public string? Kind { get; init; }

    /// <summary>The last day of free cancellation.</summary>
    public string? Deadline { get; init; }

    /// <summary>The terms in words.</summary>
    public string? Label { get; init; }

    /// <summary>The fee schedule.</summary>
    public IReadOnlyList<Penalty> Penalties { get; init; } = [];

    /// <summary>Whether the offer is refundable.</summary>
    public bool? Refundable { get; init; }
}

/// <summary>When an offer is paid.</summary>
public sealed record Payment
{
    /// <summary>"pay_now" or "reserve_now_pay_later".</summary>
    public string? Timing { get; init; }

    /// <summary>When the charge is made.</summary>
    public string? ChargeAt { get; init; }

    /// <summary>The terms in words.</summary>
    public string? Note { get; init; }
}

/// <summary>How available an offer is.</summary>
public sealed record Availability
{
    /// <summary>"available", "on_request" or "limited".</summary>
    public string? Status { get; init; }

    /// <summary>Rooms left, when known.</summary>
    public int? RoomsLeft { get; init; }
}

/// <summary>Why a result ranks where it does.</summary>
public sealed record Recommendation
{
    /// <summary>The score.</summary>
    public double? Score { get; init; }

    /// <summary>The ranking mode.</summary>
    public string? Mode { get; init; }

    /// <summary>The reasons in words.</summary>
    public IReadOnlyList<string> Reasons { get; init; } = [];
}

// ---------------------------------------------------------------------------
// search_destinations
// ---------------------------------------------------------------------------

/// <summary>One place that matches.</summary>
public sealed record DestinationCandidate
{
    /// <summary>The destination id for the next call.</summary>
    public string? DestinationId { get; init; }

    /// <summary>The name.</summary>
    public string? Name { get; init; }

    /// <summary>city, hotel, airport, landmark, region or neighbourhood.</summary>
    public string? Type { get; init; }

    /// <summary>The city.</summary>
    public string? City { get; init; }

    /// <summary>The region.</summary>
    public string? Region { get; init; }

    /// <summary>The country name.</summary>
    public string? Country { get; init; }

    /// <summary>The ISO 3166-1 alpha-2 country code.</summary>
    public string? CountryCode { get; init; }

    /// <summary>Other names of the place.</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>Latitude.</summary>
    public double? Latitude { get; init; }

    /// <summary>Longitude.</summary>
    public double? Longitude { get; init; }

    /// <summary>Distance from the given point, in km.</summary>
    public double? DistanceKm { get; init; }

    /// <summary>How sure the match is, 0 to 1.</summary>
    public double? Confidence { get; init; }

    /// <summary>Hotels at this place.</summary>
    public int? HotelCount { get; init; }

    /// <summary>A search link on the website; pass it on exactly as received.</summary>
    public string? SearchUrl { get; init; }

    /// <summary>The hotel id when the candidate is a hotel.</summary>
    public string? HotelId { get; init; }

    /// <summary>Stars when the candidate is a hotel.</summary>
    public double? Stars { get; init; }
}

/// <summary>The result of search_destinations. Without a query the covered cities arrive in <see cref="Candidates"/> too.</summary>
public sealed record DestinationSearch : OboResult
{
    /// <summary>The query as the server read it.</summary>
    public string? Query { get; init; }

    /// <summary>The query in English, when it was translated.</summary>
    public string? TranslatedQuery { get; init; }

    /// <summary>True when the list may be incomplete.</summary>
    public bool? Incomplete { get; init; }

    /// <summary>The places that match, best first.</summary>
    public IReadOnlyList<DestinationCandidate> Candidates { get; init; } = [];

    /// <summary>True when more than one place fits equally well.</summary>
    public bool? Ambiguous { get; init; }

    /// <summary>The number of candidates.</summary>
    public int? Count { get; init; }

    /// <summary>A note for the next step.</summary>
    public string? Note { get; init; }
}

// ---------------------------------------------------------------------------
// search_hotels
// ---------------------------------------------------------------------------

/// <summary>One hotel of a search.</summary>
public sealed record HotelResult
{
    /// <summary>The hotel id; pass it back exactly as received.</summary>
    public string? HotelId { get; init; }

    /// <summary>The name.</summary>
    public string? Name { get; init; }

    /// <summary>Stars.</summary>
    public double? Stars { get; init; }

    /// <summary>The city.</summary>
    public string? City { get; init; }

    /// <summary>The country name.</summary>
    public string? Country { get; init; }

    /// <summary>The ISO 3166-1 alpha-2 country code.</summary>
    public string? CountryCode { get; init; }

    /// <summary>Distance from the searched point, in km.</summary>
    public double? DistanceKm { get; init; }

    /// <summary>The guest rating, or null.</summary>
    public GuestRating? GuestRating { get; init; }

    /// <summary>The price of the lowest offer.</summary>
    public Price? Price { get; init; }

    /// <summary>The board of the lowest offer.</summary>
    public string? Board { get; init; }

    /// <summary>The last day of free cancellation, or null.</summary>
    public string? FreeCancellationUntil { get; init; }

    /// <summary>True when a refundable offer exists.</summary>
    public bool? RefundableAvailable { get; init; }

    /// <summary>True when an offer with breakfast exists.</summary>
    public bool? BreakfastAvailable { get; init; }

    /// <summary>The link to book on the website; pass it on exactly as received.</summary>
    public string? BookingUrl { get; init; }

    /// <summary>The hotel page on the website.</summary>
    public string? HotelUrl { get; init; }

    /// <summary>A photo.</summary>
    public string? PhotoUrl { get; init; }

    /// <summary>How old the price is.</summary>
    public Freshness? Freshness { get; init; }

    /// <summary>Why it ranks here, or null.</summary>
    public Recommendation? Recommendation { get; init; }
}

/// <summary>The result of search_hotels. <see cref="NextOffset"/> is null on the last page.</summary>
public sealed record HotelSearch : OboResult
{
    /// <summary>The hotels of this page.</summary>
    public IReadOnlyList<HotelResult> Results { get; init; } = [];

    /// <summary>All matching hotels.</summary>
    public int? Total { get; init; }

    /// <summary>The offset of this page.</summary>
    public int? Offset { get; init; }

    /// <summary>The offset of the next page, or null on the last page.</summary>
    public int? NextOffset { get; init; }

    /// <summary>True when some prices are missing from this answer.</summary>
    public bool? Partial { get; init; }

    /// <summary>How old the prices are.</summary>
    public Freshness? Freshness { get; init; }

    /// <summary>The currency of the prices.</summary>
    public string? Currency { get; init; }

    /// <summary>Nights of the stay.</summary>
    public int? Nights { get; init; }

    /// <summary>All results on the website.</summary>
    public string? AllResultsUrl { get; init; }

    /// <summary>Arguments the server did not recognise.</summary>
    public IReadOnlyList<string> UnrecognizedArguments { get; init; } = [];
}

// ---------------------------------------------------------------------------
// get_hotel_details
// ---------------------------------------------------------------------------

/// <summary>A point on the map.</summary>
public sealed record Coordinates
{
    /// <summary>Latitude.</summary>
    public double? Lat { get; init; }

    /// <summary>Longitude.</summary>
    public double? Lng { get; init; }
}

/// <summary>A room type of a hotel.</summary>
public sealed record HotelRoom
{
    /// <summary>The room name.</summary>
    public string? Name { get; init; }

    /// <summary>The most guests.</summary>
    public int? MaxOccupancy { get; init; }
}

/// <summary>The static details of a hotel.</summary>
public sealed record HotelInfo
{
    /// <summary>The hotel id.</summary>
    public string? HotelId { get; init; }

    /// <summary>The name.</summary>
    public string? Name { get; init; }

    /// <summary>Stars.</summary>
    public double? Stars { get; init; }

    /// <summary>The guest rating, or null.</summary>
    public GuestRating? GuestRating { get; init; }

    /// <summary>The address.</summary>
    public string? Address { get; init; }

    /// <summary>The location.</summary>
    public Coordinates? Coordinates { get; init; }

    /// <summary>The facilities.</summary>
    public IReadOnlyList<string> Facilities { get; init; } = [];

    /// <summary>The description.</summary>
    public string? Description { get; init; }

    /// <summary>The number of photos.</summary>
    public int? ImageCount { get; init; }

    /// <summary>The check-in time.</summary>
    public string? CheckInTime { get; init; }

    /// <summary>The check-out time.</summary>
    public string? CheckOutTime { get; init; }

    /// <summary>The room types.</summary>
    public IReadOnlyList<HotelRoom> Rooms { get; init; } = [];

    /// <summary>The hotel page on the website.</summary>
    public string? HotelUrl { get; init; }
}

/// <summary>The result of get_hotel_details.</summary>
public sealed record HotelDetails : OboResult
{
    /// <summary>The hotel.</summary>
    public HotelInfo? Hotel { get; init; }

    /// <summary>A note for the next step.</summary>
    public string? Note { get; init; }
}

// ---------------------------------------------------------------------------
// get_hotel_offers
// ---------------------------------------------------------------------------

/// <summary>One room offer. Its offer id expires after about 30 minutes.</summary>
public sealed record RoomOffer
{
    /// <summary>The offer id.</summary>
    public string? OfferId { get; init; }

    /// <summary>The room.</summary>
    public string? Room { get; init; }

    /// <summary>The room name.</summary>
    public string? RoomName { get; init; }

    /// <summary>The board in words.</summary>
    public string? Board { get; init; }

    /// <summary>The meal plan code.</summary>
    public string? MealPlan { get; init; }

    /// <summary>The price.</summary>
    public Price? Price { get; init; }

    /// <summary>True, false, or null when unknown.</summary>
    public bool? Refundable { get; init; }

    /// <summary>The last day of free cancellation, or null.</summary>
    public string? FreeCancellationUntil { get; init; }

    /// <summary>The cancellation terms.</summary>
    public Cancellation? Cancellation { get; init; }

    /// <summary>When it is paid.</summary>
    public Payment? Payment { get; init; }

    /// <summary>How available it is.</summary>
    public Availability? Availability { get; init; }

    /// <summary>How old the price is.</summary>
    public Freshness? Freshness { get; init; }

    /// <summary>The link to book on the website; pass it on exactly as received.</summary>
    public string? BookingUrl { get; init; }
}

/// <summary>The lowest totals among the offers.</summary>
public sealed record OffersSummary
{
    /// <summary>The lowest total.</summary>
    public Money? CheapestTotal { get; init; }

    /// <summary>The lowest refundable total.</summary>
    public Money? CheapestRefundableTotal { get; init; }
}

/// <summary>The result of get_hotel_offers.</summary>
public sealed record HotelOffers : OboResult
{
    /// <summary>The hotel.</summary>
    public HotelRef? Hotel { get; init; }

    /// <summary>The room offers.</summary>
    public IReadOnlyList<RoomOffer> Offers { get; init; } = [];

    /// <summary>True when there is at least one offer.</summary>
    public bool? Available { get; init; }

    /// <summary>The link to book on the website.</summary>
    public string? BookingUrl { get; init; }

    /// <summary>How old the prices are.</summary>
    public Freshness? Freshness { get; init; }

    /// <summary>The lowest totals.</summary>
    public OffersSummary? Summary { get; init; }

    /// <summary>When the offer ids expire.</summary>
    public string? OfferExpiresAt { get; init; }
}

// ---------------------------------------------------------------------------
// get_offer_policies
// ---------------------------------------------------------------------------

/// <summary>The price confirmed by a live check.</summary>
public sealed record ConfirmedPrice
{
    /// <summary>The total.</summary>
    public decimal? TotalPrice { get; init; }

    /// <summary>Per night.</summary>
    public decimal? PerNight { get; init; }

    /// <summary>The currency.</summary>
    public string? Currency { get; init; }

    /// <summary>The total in USD.</summary>
    public decimal? TotalPriceUsd { get; init; }

    /// <summary>Per night in USD.</summary>
    public decimal? PerNightUsd { get; init; }
}

/// <summary>One step of a cancellation fee schedule.</summary>
public sealed record PolicyPenalty
{
    /// <summary>From this date.</summary>
    public string? From { get; init; }

    /// <summary>To this date, or null for open ended.</summary>
    public string? To { get; init; }

    /// <summary>fixed, percent or nights.</summary>
    public string? Kind { get; init; }

    /// <summary>The fee in USD.</summary>
    public decimal? FeeUsd { get; init; }

    /// <summary>The fee as a percentage.</summary>
    public double? FeePercent { get; init; }

    /// <summary>The fee in nights.</summary>
    public double? FeeNights { get; init; }

    /// <summary>The fee in <see cref="FeeCurrency"/>.</summary>
    public decimal? Fee { get; init; }

    /// <summary>The currency of <see cref="Fee"/>.</summary>
    public string? FeeCurrency { get; init; }

    /// <summary>The fee as an amount.</summary>
    public Money? FeeMoney { get; init; }
}

/// <summary>The result of get_offer_policies.</summary>
public sealed record OfferPolicies : OboResult
{
    /// <summary>The offer id.</summary>
    public string? OfferId { get; init; }

    /// <summary>The hotel.</summary>
    public HotelRef? Hotel { get; init; }

    /// <summary>The room.</summary>
    public string? Room { get; init; }

    /// <summary>The board in words.</summary>
    public string? Board { get; init; }

    /// <summary>The meal plan code.</summary>
    public string? MealPlan { get; init; }

    /// <summary>Check-in date.</summary>
    public string? CheckIn { get; init; }

    /// <summary>Check-out date.</summary>
    public string? CheckOut { get; init; }

    /// <summary>Nights.</summary>
    public int? Nights { get; init; }

    /// <summary>The confirmed price.</summary>
    public ConfirmedPrice? ConfirmedPrice { get; init; }

    /// <summary>The price block.</summary>
    public Price? Price { get; init; }

    /// <summary>True when the price changed since the search.</summary>
    public bool? PriceChangedSinceSearch { get; init; }

    /// <summary>The currency.</summary>
    public string? Currency { get; init; }

    /// <summary>True when cancellation is free now.</summary>
    public bool? FreeCancellation { get; init; }

    /// <summary>The last day of free cancellation.</summary>
    public string? FreeCancellationUntil { get; init; }

    /// <summary>The cancellation terms.</summary>
    public Cancellation? Cancellation { get; init; }

    /// <summary>The fee schedule.</summary>
    public IReadOnlyList<PolicyPenalty> Penalties { get; init; } = [];

    /// <summary>Restrictions in words.</summary>
    public IReadOnlyList<string> Restrictions { get; init; } = [];

    /// <summary>When it is paid.</summary>
    public Payment? Payment { get; init; }

    /// <summary>A note.</summary>
    public string? Note { get; init; }

    /// <summary>The link to book on the website; pass it on exactly as received.</summary>
    public string? BookingUrl { get; init; }
}

// ---------------------------------------------------------------------------
// get_price_calendar
// ---------------------------------------------------------------------------

/// <summary>The lowest priced night.</summary>
public sealed record CheapestNight
{
    /// <summary>The date.</summary>
    public string? Date { get; init; }

    /// <summary>The amount.</summary>
    public decimal? Amount { get; init; }
}

/// <summary>The result of get_price_calendar.</summary>
public sealed record PriceCalendar : OboResult
{
    /// <summary>The hotel.</summary>
    public HotelRef? Hotel { get; init; }

    /// <summary>The first night.</summary>
    public string? StartDate { get; init; }

    /// <summary>The day after the last night.</summary>
    public string? EndDate { get; init; }

    /// <summary>The currency.</summary>
    public string? Currency { get; init; }

    /// <summary>The nightly amount by date; null when there is no price.</summary>
    public IReadOnlyDictionary<string, decimal?> Nights { get; init; } = new Dictionary<string, decimal?>();

    /// <summary>Nights with a price.</summary>
    public int? NightsWithPrices { get; init; }

    /// <summary>The lowest priced night.</summary>
    public CheapestNight? CheapestNight { get; init; }

    /// <summary>How old the prices are.</summary>
    public Freshness? Freshness { get; init; }

    /// <summary>True when some nights are missing.</summary>
    public bool? Partial { get; init; }
}

// ---------------------------------------------------------------------------
// find_deals
// ---------------------------------------------------------------------------

/// <summary>One low priced short stay.</summary>
public sealed record Deal
{
    /// <summary>Check-in date.</summary>
    public string? CheckIn { get; init; }

    /// <summary>Check-out date.</summary>
    public string? CheckOut { get; init; }

    /// <summary>The hotel id.</summary>
    public string? HotelId { get; init; }

    /// <summary>The hotel name.</summary>
    public string? Hotel { get; init; }

    /// <summary>Stars.</summary>
    public double? Stars { get; init; }

    /// <summary>The board in words.</summary>
    public string? Board { get; init; }

    /// <summary>The meal plan code.</summary>
    public string? MealPlan { get; init; }

    /// <summary>The last day of free cancellation, or null.</summary>
    public string? FreeCancellationUntil { get; init; }

    /// <summary>The price.</summary>
    public Price? Price { get; init; }

    /// <summary>The link to book on the website; pass it on exactly as received.</summary>
    public string? BookingUrl { get; init; }
}

/// <summary>The result of find_deals.</summary>
public sealed record DealSearch : OboResult
{
    /// <summary>The destination.</summary>
    public string? Destination { get; init; }

    /// <summary>Nights per stay.</summary>
    public int? Nights { get; init; }

    /// <summary>The deals.</summary>
    public IReadOnlyList<Deal> Deals { get; init; } = [];

    /// <summary>The check-in dates looked at.</summary>
    public IReadOnlyList<string> WindowsChecked { get; init; } = [];

    /// <summary>The check-in dates not checked this time.</summary>
    public IReadOnlyList<string> WindowsSkipped { get; init; } = [];

    /// <summary>The currency.</summary>
    public string? Currency { get; init; }

    /// <summary>True when some windows are missing.</summary>
    public bool? Partial { get; init; }

    /// <summary>A note.</summary>
    public string? Note { get; init; }
}

// ---------------------------------------------------------------------------
// plan_trips
// ---------------------------------------------------------------------------

/// <summary>One stay that fits the budget.</summary>
public sealed record TripOffer
{
    /// <summary>The hotel id.</summary>
    public string? HotelId { get; init; }

    /// <summary>The hotel name.</summary>
    public string? Name { get; init; }

    /// <summary>The city.</summary>
    public string? City { get; init; }

    /// <summary>The country.</summary>
    public string? Country { get; init; }

    /// <summary>Check-in date.</summary>
    public string? CheckIn { get; init; }

    /// <summary>Check-out date.</summary>
    public string? CheckOut { get; init; }

    /// <summary>The total.</summary>
    public decimal? TotalPrice { get; init; }

    /// <summary>Per night.</summary>
    public decimal? PerNight { get; init; }

    /// <summary>The price block.</summary>
    public Price? Price { get; init; }

    /// <summary>What is left of the budget.</summary>
    public decimal? Leftover { get; init; }

    /// <summary>The currency.</summary>
    public string? Currency { get; init; }

    /// <summary>True when it is over the budget.</summary>
    public bool? OverBudget { get; init; }

    /// <summary>Why it fits, in words.</summary>
    public string? Why { get; init; }

    /// <summary>A photo, or null.</summary>
    public string? PhotoUrl { get; init; }

    /// <summary>The link to book on the website; pass it on exactly as received.</summary>
    public string? BookingUrl { get; init; }
}

/// <summary>The result of plan_trips.</summary>
public sealed record TripPlan : OboResult
{
    /// <summary>The budget: an amount object in current answers, a number in older ones, so it is kept as JSON.</summary>
    public JsonElement? Budget { get; init; }

    /// <summary>The stays.</summary>
    public IReadOnlyList<TripOffer> Offers { get; init; } = [];

    /// <summary>The budget planner on the website.</summary>
    public string? PlannerUrl { get; init; }

    /// <summary>The lowest price found.</summary>
    public decimal? MinPriceFound { get; init; }

    /// <summary>True when the filters were relaxed to find stays.</summary>
    public bool? Relaxed { get; init; }
}

// ---------------------------------------------------------------------------
// get_trip_ideas
// ---------------------------------------------------------------------------

/// <summary>One destination idea.</summary>
public sealed record TripIdea
{
    /// <summary>The city.</summary>
    public string? City { get; init; }

    /// <summary>Why, in words.</summary>
    public string? Why { get; init; }

    /// <summary>Hotels there on the website.</summary>
    public int? HotelsOnObo { get; init; }

    /// <summary>A search link on the website.</summary>
    public string? SearchUrl { get; init; }

    /// <summary>The destination id.</summary>
    public string? DestinationId { get; init; }
}

/// <summary>The result of get_trip_ideas.</summary>
public sealed record TripIdeas : OboResult
{
    /// <summary>The theme.</summary>
    public string? Theme { get; init; }

    /// <summary>The ideas.</summary>
    public IReadOnlyList<TripIdea> Ideas { get; init; } = [];

    /// <summary>The themes there are.</summary>
    public IReadOnlyList<string> AvailableThemes { get; init; } = [];
}

// ---------------------------------------------------------------------------
// list_brand_hotels
// ---------------------------------------------------------------------------

/// <summary>A hotel brand.</summary>
public sealed record Brand
{
    /// <summary>The name.</summary>
    public string? Name { get; init; }

    /// <summary>The slug.</summary>
    public string? Slug { get; init; }

    /// <summary>The brand family.</summary>
    public string? Family { get; init; }

    /// <summary>Hotels of the brand on the website.</summary>
    public int? HotelsOnObo { get; init; }

    /// <summary>Countries with hotels of the brand.</summary>
    public int? Countries { get; init; }

    /// <summary>True when there is a worldwide page.</summary>
    public bool? HasWorldwidePage { get; init; }

    /// <summary>The worldwide page, or null.</summary>
    public string? WorldwidePageUrl { get; init; }

    /// <summary>The brand index page.</summary>
    public string? IndexUrl { get; init; }
}

/// <summary>A region with hotels of the brand.</summary>
public sealed record BrandRegion
{
    /// <summary>The region code.</summary>
    public string? Region { get; init; }

    /// <summary>The region name.</summary>
    public string? Label { get; init; }

    /// <summary>Hotels.</summary>
    public int? Hotels { get; init; }

    /// <summary>Countries.</summary>
    public int? Countries { get; init; }

    /// <summary>The from price.</summary>
    public Money? FromPrice { get; init; }
}

/// <summary>A country with hotels of the brand.</summary>
public sealed record BrandCountry
{
    /// <summary>The ISO 3166-1 alpha-2 code.</summary>
    public string? Code { get; init; }

    /// <summary>The name.</summary>
    public string? Name { get; init; }

    /// <summary>The region code.</summary>
    public string? Region { get; init; }

    /// <summary>Hotels.</summary>
    public int? Hotels { get; init; }

    /// <summary>The from price.</summary>
    public Money? FromPrice { get; init; }

    /// <summary>The cities, as the server sends them.</summary>
    public JsonElement? Cities { get; init; }

    /// <summary>A page on the website.</summary>
    public string? Url { get; init; }
}

/// <summary>A hotel of the brand.</summary>
public sealed record BrandHotel
{
    /// <summary>The hotel page on the website.</summary>
    public string? Url { get; init; }

    /// <summary>The from price.</summary>
    public Money? Price { get; init; }
}

/// <summary>The result of list_brand_hotels.</summary>
public sealed record BrandHotels : OboResult
{
    /// <summary>The brand.</summary>
    public Brand? Brand { get; init; }

    /// <summary>Which brands are listed, in words.</summary>
    public string? Threshold { get; init; }

    /// <summary>The from price.</summary>
    public Money? FromPrice { get; init; }

    /// <summary>The regions.</summary>
    public IReadOnlyList<BrandRegion> Regions { get; init; } = [];

    /// <summary>The countries.</summary>
    public IReadOnlyList<BrandCountry> Countries { get; init; } = [];

    /// <summary>The hotels.</summary>
    public IReadOnlyList<BrandHotel> Hotels { get; init; } = [];

    /// <summary>The brand page on the website.</summary>
    public string? Url { get; init; }

    /// <summary>The currency.</summary>
    public string? Currency { get; init; }
}

// ---------------------------------------------------------------------------
// compare_hotels
// ---------------------------------------------------------------------------

/// <summary>One hotel of a comparison.</summary>
public sealed record ComparisonRow
{
    /// <summary>The hotel id.</summary>
    public string? HotelId { get; init; }

    /// <summary>True when it has an offer.</summary>
    public bool? Available { get; init; }

    /// <summary>The lowest total.</summary>
    public Money? Total { get; init; }

    /// <summary>The lowest price per night.</summary>
    public Money? Nightly { get; init; }

    /// <summary>The lowest total in USD.</summary>
    public decimal? TotalUsd { get; init; }

    /// <summary>The lowest refundable total, or null.</summary>
    public Money? CheapestRefundableTotal { get; init; }

    /// <summary>The offer id of the lowest offer.</summary>
    public string? CheapestOfferId { get; init; }

    /// <summary>The link to book on the website; pass it on exactly as received.</summary>
    public string? BookingUrl { get; init; }

    /// <summary>How old the price is.</summary>
    public Freshness? Freshness { get; init; }
}

/// <summary>The result of compare_hotels.</summary>
public sealed record HotelComparison : OboResult
{
    /// <summary>One row per hotel.</summary>
    public IReadOnlyList<ComparisonRow> Comparison { get; init; } = [];

    /// <summary>A category such as "cheapest" mapped to a hotel id.</summary>
    public IReadOnlyDictionary<string, string?> Winners { get; init; } = new Dictionary<string, string?>();

    /// <summary>Amenities all the hotels have.</summary>
    public IReadOnlyList<string> SharedAmenities { get; init; } = [];
}

// ---------------------------------------------------------------------------
// search_flexible_dates
// ---------------------------------------------------------------------------

/// <summary>One stay of a flexible date search.</summary>
public sealed record FlexibleDateResult
{
    /// <summary>Check-in date.</summary>
    public string? CheckIn { get; init; }

    /// <summary>Check-out date.</summary>
    public string? CheckOut { get; init; }

    /// <summary>Nights.</summary>
    public int? Nights { get; init; }

    /// <summary>The price.</summary>
    public Price? Price { get; init; }

    /// <summary>The saving against the median total.</summary>
    public decimal? SavingsVsMedian { get; init; }

    /// <summary>The hotel.</summary>
    public HotelRef? Hotel { get; init; }

    /// <summary>A search link on the website.</summary>
    public string? SearchUrl { get; init; }

    /// <summary>The link to book on the website; pass it on exactly as received.</summary>
    public string? BookingUrl { get; init; }

    /// <summary>How old the price is.</summary>
    public Freshness? Freshness { get; init; }
}

/// <summary>The result of search_flexible_dates.</summary>
public sealed record FlexibleDates : OboResult
{
    /// <summary>hotel or destination.</summary>
    public string? Mode { get; init; }

    /// <summary>The stays, lowest first.</summary>
    public IReadOnlyList<FlexibleDateResult> Results { get; init; } = [];

    /// <summary>The median total.</summary>
    public decimal? MedianTotal { get; init; }

    /// <summary>How old the prices are.</summary>
    public Freshness? Freshness { get; init; }

    /// <summary>True when some windows are missing.</summary>
    public bool? Partial { get; init; }
}

// ---------------------------------------------------------------------------
// find_cheapest_weekends
// ---------------------------------------------------------------------------

/// <summary>One upcoming weekend. Its price is indicative, from tracked prices: confirm it with a live search.</summary>
public sealed record Weekend
{
    /// <summary>Check-in date.</summary>
    public string? CheckIn { get; init; }

    /// <summary>Check-out date.</summary>
    public string? CheckOut { get; init; }

    /// <summary>The weekend in words.</summary>
    public string? Label { get; init; }

    /// <summary>The indicative price.</summary>
    public Price? Price { get; init; }

    /// <summary>The saving in percent.</summary>
    public double? SavingPct { get; init; }

    /// <summary>A search link on the website; pass it on exactly as received.</summary>
    public string? SearchUrl { get; init; }
}

/// <summary>The result of find_cheapest_weekends.</summary>
public sealed record WeekendSearch : OboResult
{
    /// <summary>The destination.</summary>
    public string? Destination { get; init; }

    /// <summary>The country.</summary>
    public string? Country { get; init; }

    /// <summary>True when the site tracks prices for this place.</summary>
    public bool? Tracked { get; init; }

    /// <summary>Weeks looked at.</summary>
    public int? Weeks { get; init; }

    /// <summary>The currency.</summary>
    public string? Currency { get; init; }

    /// <summary>A note.</summary>
    public string? Note { get; init; }

    /// <summary>The weekends, lowest first.</summary>
    public IReadOnlyList<Weekend> Weekends { get; init; } = [];
}

// ---------------------------------------------------------------------------
// get_booking_link
// ---------------------------------------------------------------------------

/// <summary>The link block of get_booking_link.</summary>
public sealed record LinkInfo
{
    /// <summary>The link; pass it on exactly as received.</summary>
    public string? Url { get; init; }

    /// <summary>When it expires.</summary>
    public string? ExpiresAt { get; init; }

    /// <summary>True when the website checks the price again on opening.</summary>
    public bool? Revalidate { get; init; }

    /// <summary>The room name.</summary>
    public string? RoomName { get; init; }

    /// <summary>A note.</summary>
    public string? Note { get; init; }
}

/// <summary>An offer by id.</summary>
public sealed record OfferRef
{
    /// <summary>The offer id.</summary>
    public string? OfferId { get; init; }
}

/// <summary>The result of get_booking_link. Pass <see cref="Url"/> on exactly as received.</summary>
public sealed record BookingLink : OboResult
{
    /// <summary>The link to book on the website.</summary>
    public string? Url { get; init; }

    /// <summary>When it expires.</summary>
    public string? ExpiresAt { get; init; }

    /// <summary>True when the website checks the price again on opening.</summary>
    public bool? Revalidate { get; init; }

    /// <summary>The link block.</summary>
    public LinkInfo? Link { get; init; }

    /// <summary>The hotel.</summary>
    public HotelRef? Hotel { get; init; }

    /// <summary>The offer.</summary>
    public OfferRef? Offer { get; init; }

    /// <summary>An object or a string, as the server sends it.</summary>
    public JsonElement? Destination { get; init; }

    /// <summary>The stay, as the server sends it.</summary>
    public JsonElement? Stay { get; init; }
}
