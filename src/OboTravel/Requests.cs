namespace OneBookingOnline.OboTravel;

// The request records. Each property is sent under its snake case name
// (CheckIn as check_in); a null property is left out of the request, while
// false and 0 are sent. Dates are YYYY-MM-DD strings.

/// <summary>The occupancy arguments shared by the stay tools.</summary>
public abstract record StayRequest
{
    /// <summary>Adults per room (1 to 8).</summary>
    public int? Adults { get; init; }

    /// <summary>Children per room (0 to 4).</summary>
    public int? Children { get; init; }

    /// <summary>The age (0 to 17) of each child.</summary>
    public IReadOnlyList<int>? ChildrenAges { get; init; }

    /// <summary>A number of rooms, or the occupancy of each room.</summary>
    public Rooms? Rooms { get; init; }

    /// <summary>An ISO 4217 currency code; the server's default is USD.</summary>
    public string? Currency { get; init; }
}

/// <summary>Arguments of search_destinations. Without <see cref="Query"/> it lists covered cities.</summary>
public sealed record SearchDestinationsRequest
{
    /// <summary>The place as the user wrote it (2 to 80 characters), in any language.</summary>
    public string? Query { get; init; }

    /// <summary>An ISO 3166-1 alpha-2 country code.</summary>
    public string? Country { get; init; }

    /// <summary>Latitude of a point to rank candidates by.</summary>
    public double? Latitude { get; init; }

    /// <summary>Longitude of a point to rank candidates by.</summary>
    public double? Longitude { get; init; }

    /// <summary>The most candidates (1 to 12, default 8).</summary>
    public int? Limit { get; init; }
}

/// <summary>Arguments of search_hotels, a live price search. One page per call: for the next page set <see cref="Offset"/> to the last answer's next offset.</summary>
public sealed record SearchHotelsRequest : StayRequest
{
    /// <summary>Check-in date, YYYY-MM-DD.</summary>
    public required string CheckIn { get; init; }

    /// <summary>Check-out date, YYYY-MM-DD (at most 30 nights).</summary>
    public required string CheckOut { get; init; }

    /// <summary>A destination by name.</summary>
    public string? Destination { get; init; }

    /// <summary>A destination id from search_destinations.</summary>
    public string? DestinationId { get; init; }

    /// <summary>Latitude of a point to search around.</summary>
    public double? Latitude { get; init; }

    /// <summary>Longitude of a point to search around.</summary>
    public double? Longitude { get; init; }

    /// <summary>The largest distance from the point, in km.</summary>
    public double? MaxDistanceKm { get; init; }

    /// <summary>The fewest stars.</summary>
    public int? MinStars { get; init; }

    /// <summary>Only these star ratings.</summary>
    public IReadOnlyList<int>? StarRatings { get; init; }

    /// <summary>The highest total price of the stay.</summary>
    public decimal? MaxTotalPrice { get; init; }

    /// <summary>The lowest total price of the stay.</summary>
    public decimal? MinTotalPrice { get; init; }

    /// <summary>The lowest guest rating.</summary>
    public double? GuestRatingMin { get; init; }

    /// <summary>A meal plan, such as breakfast.</summary>
    public string? MealPlan { get; init; }

    /// <summary>Only offers with free cancellation.</summary>
    public bool? RefundableOnly { get; init; }

    /// <summary>Part of a hotel name.</summary>
    public string? HotelName { get; init; }

    /// <summary>A hotel brand.</summary>
    public string? Brand { get; init; }

    /// <summary>A neighbourhood.</summary>
    public string? Neighborhood { get; init; }

    /// <summary>Amenities every result must have.</summary>
    public IReadOnlyList<string>? Amenities { get; init; }

    /// <summary>An ISO 3166-1 alpha-2 country code.</summary>
    public string? Country { get; init; }

    /// <summary>The sort order.</summary>
    public string? Sort { get; init; }

    /// <summary>Results per page (1 to 30, default 15).</summary>
    public int? Limit { get; init; }

    /// <summary>The first result of the page.</summary>
    public int? Offset { get; init; }
}

/// <summary>Arguments of get_hotel_details.</summary>
public sealed record GetHotelDetailsRequest
{
    /// <summary>The hotel id, exactly as received.</summary>
    public required string HotelId { get; init; }
}

/// <summary>Arguments of get_hotel_offers, a live price search.</summary>
public sealed record GetHotelOffersRequest : StayRequest
{
    /// <summary>The hotel id, exactly as received.</summary>
    public required string HotelId { get; init; }

    /// <summary>Check-in date, YYYY-MM-DD.</summary>
    public required string CheckIn { get; init; }

    /// <summary>Check-out date, YYYY-MM-DD.</summary>
    public required string CheckOut { get; init; }

    /// <summary>Only offers with free cancellation.</summary>
    public bool? RefundableOnly { get; init; }

    /// <summary>A meal plan, such as breakfast.</summary>
    public string? MealPlan { get; init; }
}

/// <summary>Arguments of get_offer_policies, a live check of one offer.</summary>
public sealed record GetOfferPoliciesRequest
{
    /// <summary>The offer id (24 hex characters). It expires after about 30 minutes.</summary>
    public required string OfferId { get; init; }

    /// <summary>An ISO 4217 currency code.</summary>
    public string? Currency { get; init; }
}

/// <summary>Arguments of get_price_calendar, live nightly prices.</summary>
public sealed record GetPriceCalendarRequest
{
    /// <summary>The hotel id, exactly as received.</summary>
    public required string HotelId { get; init; }

    /// <summary>The first night, YYYY-MM-DD.</summary>
    public required string StartDate { get; init; }

    /// <summary>The day after the last night, YYYY-MM-DD.</summary>
    public string? EndDate { get; init; }

    /// <summary>Adults.</summary>
    public int? Adults { get; init; }

    /// <summary>An ISO 4217 currency code.</summary>
    public string? Currency { get; init; }
}

/// <summary>Arguments of find_deals, low priced short stays in a place.</summary>
public sealed record FindDealsRequest : StayRequest
{
    /// <summary>A destination by name.</summary>
    public required string Destination { get; init; }

    /// <summary>Nights per stay (1 to 7, default 2).</summary>
    public int? Nights { get; init; }
}

/// <summary>Arguments of plan_trips, stays that fit a total budget.</summary>
public sealed record PlanTripsRequest
{
    /// <summary>The total budget for the whole stay (50 to 100000).</summary>
    public required decimal Budget { get; init; }

    /// <summary>An ISO 4217 currency code.</summary>
    public string? Currency { get; init; }

    /// <summary>Travellers (1 to 30).</summary>
    public int? Travellers { get; init; }

    /// <summary>Children among them.</summary>
    public int? Children { get; init; }

    /// <summary>The age of each child.</summary>
    public IReadOnlyList<int>? ChildAges { get; init; }

    /// <summary>Rooms.</summary>
    public int? Rooms { get; init; }

    /// <summary>Nights (1 to 30).</summary>
    public int? Nights { get; init; }

    /// <summary>When, in the server's words, such as next_month.</summary>
    public string? When { get; init; }

    /// <summary>The fewest stars: 0, 3, 4 or 5.</summary>
    public int? MinStars { get; init; }

    /// <summary>Whether the number of nights may change.</summary>
    public bool? FlexNights { get; init; }

    /// <summary>A board type, such as breakfast.</summary>
    public string? Board { get; init; }

    /// <summary>Only offers with free cancellation.</summary>
    public bool? RefundableOnly { get; init; }

    /// <summary>Vibes such as beach, ski, party, spa or adults_only.</summary>
    public IReadOnlyList<string>? Vibes { get; init; }

    /// <summary>Destinations to consider.</summary>
    public IReadOnlyList<string>? Destinations { get; init; }

    /// <summary>Latitude of a point to stay near.</summary>
    public double? NearLat { get; init; }

    /// <summary>Longitude of a point to stay near.</summary>
    public double? NearLng { get; init; }

    /// <summary>The radius around the point, in km.</summary>
    public int? RadiusKm { get; init; }

    /// <summary>A name for the point.</summary>
    public string? NearLabel { get; init; }

    /// <summary>The wish in the traveller's own words.</summary>
    public string? FreeText { get; init; }
}

/// <summary>Arguments of get_trip_ideas. Without a theme it lists the themes.</summary>
public sealed record GetTripIdeasRequest
{
    /// <summary>A theme, such as beach, city_break, luxury, budget, culture or family.</summary>
    public string? Theme { get; init; }
}

/// <summary>Arguments of list_brand_hotels.</summary>
public sealed record ListBrandHotelsRequest
{
    /// <summary>The brand name.</summary>
    public required string Brand { get; init; }

    /// <summary>An ISO 3166-1 alpha-2 country code.</summary>
    public string? Country { get; init; }

    /// <summary>A region, such as europe.</summary>
    public string? Region { get; init; }

    /// <summary>An ISO 4217 currency code.</summary>
    public string? Currency { get; init; }
}

/// <summary>Arguments of compare_hotels, a live comparison of 2 to 4 hotels for the same stay.</summary>
public sealed record CompareHotelsRequest : StayRequest
{
    /// <summary>2 to 4 hotel ids, exactly as received.</summary>
    public required IReadOnlyList<string> HotelIds { get; init; }

    /// <summary>Check-in date, YYYY-MM-DD.</summary>
    public required string CheckIn { get; init; }

    /// <summary>Check-out date, YYYY-MM-DD.</summary>
    public required string CheckOut { get; init; }

    /// <summary>Only offers with free cancellation.</summary>
    public bool? RefundableOnly { get; init; }

    /// <summary>A meal plan, such as breakfast.</summary>
    public string? MealPlan { get; init; }

    /// <summary>Latitude of a point to measure distances from.</summary>
    public double? Latitude { get; init; }

    /// <summary>Longitude of a point to measure distances from.</summary>
    public double? Longitude { get; init; }

    /// <summary>A name for the point.</summary>
    public string? PointLabel { get; init; }
}

/// <summary>Arguments of search_flexible_dates: the lowest priced dates inside a window. The server picks the windows.</summary>
public sealed record SearchFlexibleDatesRequest : StayRequest
{
    /// <summary>The earliest check-in, YYYY-MM-DD.</summary>
    public required string EarliestCheckIn { get; init; }

    /// <summary>The latest check-out, YYYY-MM-DD.</summary>
    public required string LatestCheckOut { get; init; }

    /// <summary>A hotel id, exactly as received.</summary>
    public string? HotelId { get; init; }

    /// <summary>The older name of the same value as <see cref="HotelId"/>.</summary>
    public string? HotelToken { get; init; }

    /// <summary>A destination by name.</summary>
    public string? Destination { get; init; }

    /// <summary>A destination id from search_destinations.</summary>
    public string? DestinationId { get; init; }

    /// <summary>Nights per stay (1 to 14).</summary>
    public int? Nights { get; init; }

    /// <summary>The highest total price of a stay.</summary>
    public decimal? MaxTotalPrice { get; init; }

    /// <summary>Only weekend stays.</summary>
    public bool? WeekendsOnly { get; init; }

    /// <summary>The fewest stars.</summary>
    public int? MinStars { get; init; }

    /// <summary>The lowest guest rating.</summary>
    public double? GuestRatingMin { get; init; }
}

/// <summary>Arguments of find_cheapest_weekends. The totals it returns are indicative, from tracked prices.</summary>
public sealed record FindCheapestWeekendsRequest
{
    /// <summary>A destination by name.</summary>
    public string? Destination { get; init; }

    /// <summary>A destination id from search_destinations.</summary>
    public string? DestinationId { get; init; }

    /// <summary>Weeks ahead to look at (1 to 26, default 12).</summary>
    public int? Weeks { get; init; }

    /// <summary>An ISO 4217 currency code.</summary>
    public string? Currency { get; init; }
}

/// <summary>Arguments of get_booking_link.</summary>
public sealed record GetBookingLinkRequest : StayRequest
{
    /// <summary>An offer id from get_hotel_offers.</summary>
    public string? OfferId { get; init; }

    /// <summary>A hotel id, exactly as received.</summary>
    public string? HotelId { get; init; }

    /// <summary>The older name of the same value as <see cref="HotelId"/>.</summary>
    public string? HotelToken { get; init; }

    /// <summary>A destination by name.</summary>
    public string? Destination { get; init; }

    /// <summary>A destination id from search_destinations.</summary>
    public string? DestinationId { get; init; }

    /// <summary>Check-in date, YYYY-MM-DD.</summary>
    public string? CheckIn { get; init; }

    /// <summary>Check-out date, YYYY-MM-DD.</summary>
    public string? CheckOut { get; init; }

    /// <summary>
    /// Where the link was made (at most 40 characters of a to z, 0 to 9, <c>_</c>, <c>.</c>, <c>-</c>).
    /// Null sends the client's <see cref="OboTravelOptions.SourceContext"/>; an empty string sends none.
    /// </summary>
    public string? SourceContext { get; init; }
}
