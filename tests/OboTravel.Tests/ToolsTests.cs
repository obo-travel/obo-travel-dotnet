using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using static OneBookingOnline.OboTravel.Tests.TestSupport;

namespace OneBookingOnline.OboTravel.Tests;

public sealed class ToolsTests : IDisposable
{
    private readonly MockMcpServer _mock = new();
    private readonly OboTravelClient _client;
    private readonly HashSet<string> _seen = [];

    public ToolsTests() => _client = NewClient(_mock.Url);

    public void Dispose()
    {
        _client.Dispose();
        _mock.Dispose();
    }

    /// <summary>Runs one call and checks the single request it sent and that Raw is the fixture.</summary>
    private async Task<T> Check<T>(string tool, string expectedArgs, Func<Task<T>> call)
        where T : OboResult
    {
        _seen.Add(tool);
        _mock.Reset();
        var result = await call();
        var request = _mock.OnlyRequest();
        Assert.Equal("2.0", request.Body!["jsonrpc"]!.GetValue<string>());
        Assert.Equal("tools/call", request.Method);
        Assert.Equal(tool, request.Body["params"]!["name"]!.GetValue<string>());
        JsonEqual(expectedArgs, request.Arguments, $"arguments of {tool}");
        JsonEqual(MockMcpServer.Fixture(tool), result.Raw, $"raw of {tool}");
        return result;
    }

    [Fact]
    public async Task EveryToolSendsItsArgumentsAndParsesItsFixture()
    {
        var destinations = await Check("search_destinations", """{"query":"Lisbon","limit":3}""",
            () => _client.SearchDestinationsAsync(new() { Query = "Lisbon", Limit = 3 }));
        Assert.Equal(2, destinations.Candidates.Count);
        Assert.Equal("d_example_lisbon", destinations.Candidates[0].DestinationId);
        Assert.Equal(["Lisboa"], destinations.Candidates[0].Aliases);
        Assert.Equal("h_example_001", destinations.Candidates[1].HotelId);
        Assert.Null(destinations.TranslatedQuery);

        var hotels = await Check(
            "search_hotels",
            """{"destination":"Lisbon","check_in":"2027-05-12","check_out":"2027-05-15","adults":2,"rooms":1}""",
            () => _client.SearchHotelsAsync(new()
            {
                CheckIn = "2027-05-12", CheckOut = "2027-05-15", Destination = "Lisbon", Adults = 2, Rooms = 1,
            }));
        Assert.Equal(2, hotels.Results.Count);
        Assert.Equal("300 USD", hotels.Results[0].Price!.ToString());
        Assert.Null(hotels.NextOffset);
        Assert.Equal(8.5, hotels.Results[0].GuestRating!.Score);
        Assert.Equal("Lowest price with free cancellation.", hotels.Results[0].Recommendation!.Reasons[0]);
        Assert.Null(hotels.Results[1].GuestRating);
        Assert.Null(hotels.Results[1].Freshness!.QuotedAt);
        Assert.Null(hotels.Results[1].Freshness!.AgeSeconds);
        Assert.Null(hotels.Results[1].Recommendation);

        var details = await Check("get_hotel_details", """{"hotel_id":"h_example_001"}""",
            () => _client.GetHotelDetailsAsync(new() { HotelId = "h_example_001" }));
        Assert.Equal("Harbour View Hotel", details.Hotel!.Name);
        Assert.Equal(2, details.Hotel.Rooms.Count);
        Assert.Equal(38.7, details.Hotel.Coordinates!.Lat);
        Assert.Null(details.Hotel.CheckInTime);

        var offers = await Check(
            "get_hotel_offers",
            """{"hotel_id":"h_example_001","check_in":"2027-05-12","check_out":"2027-05-15","currency":"EUR"}""",
            () => _client.GetHotelOffersAsync(new()
            {
                HotelId = "h_example_001", CheckIn = "2027-05-12", CheckOut = "2027-05-15", Currency = "EUR",
            }));
        var first = offers.Offers[0];
        Assert.Equal("0123456789abcdef01234567", first.OfferId);
        Assert.Equal("reserve_now_pay_later", first.Payment!.Timing);
        Assert.Equal(100m, first.Cancellation!.Penalties[0].Amount!.Amount);
        Assert.False(first.Price!.TaxesIncluded);
        Assert.Equal("EUR", first.Price.ExtraCharges[0].Amount!.Currency);
        Assert.Null(first.Availability!.RoomsLeft);
        Assert.Null(offers.Offers[1].Price!.TaxesIncluded);
        Assert.Equal(2, offers.Offers[1].Availability!.RoomsLeft);
        Assert.Equal(300m, offers.Summary!.CheapestTotal!.Amount);

        var policies = await Check("get_offer_policies", """{"offer_id":"0123456789abcdef01234567"}""",
            () => _client.GetOfferPoliciesAsync(new() { OfferId = "0123456789abcdef01234567" }));
        Assert.Equal(300m, policies.ConfirmedPrice!.TotalPrice);
        Assert.Equal("percent", policies.Penalties[0].Kind);
        Assert.Null(policies.Penalties[1].FeeMoney);
        Assert.False(policies.PriceChangedSinceSearch);
        Assert.Equal("Photo ID required at check in.", policies.Restrictions[0]);

        var calendar = await Check(
            "get_price_calendar",
            """{"hotel_id":"h_example_001","start_date":"2027-05-01","end_date":"2027-05-05"}""",
            () => _client.GetPriceCalendarAsync(new() { HotelId = "h_example_001", StartDate = "2027-05-01", EndDate = "2027-05-05" }));
        Assert.Equal(4, calendar.Nights.Count);
        Assert.Equal(90m, calendar.Nights["2027-05-03"]);
        Assert.True(calendar.Nights.ContainsKey("2027-05-04"));
        Assert.Null(calendar.Nights["2027-05-04"]);
        Assert.Equal("2027-05-03", calendar.CheapestNight!.Date);

        var deals = await Check("find_deals", """{"destination":"Lisbon","nights":2}""",
            () => _client.FindDealsAsync(new() { Destination = "Lisbon", Nights = 2 }));
        Assert.Equal("Harbour View Hotel", deals.Deals[0].Hotel);
        Assert.Equal(2, deals.WindowsChecked.Count);
        Assert.Equal("2027-05-26", deals.WindowsSkipped[0]);

        var plan = await Check("plan_trips", """{"budget":1000,"vibes":["beach"],"min_stars":0}""",
            () => _client.PlanTripsAsync(new() { Budget = 1000, Vibes = ["beach"], MinStars = 0 }));
        Assert.Equal(1000m, plan.Budget!.Value.GetProperty("amount").GetDecimal());
        Assert.Equal(760m, plan.Offers[0].Leftover);
        Assert.False(string.IsNullOrEmpty(plan.PlannerUrl));
        Assert.Null(plan.Offers[0].PhotoUrl);

        var ideas = await Check("get_trip_ideas", "{}", () => _client.GetTripIdeasAsync());
        Assert.Single(ideas.Ideas);
        Assert.Equal(["city_break", "beach", "family"], ideas.AvailableThemes);

        var brand = await Check("list_brand_hotels", """{"brand":"Example Collection","region":"europe"}""",
            () => _client.ListBrandHotelsAsync(new() { Brand = "Example Collection", Region = "europe" }));
        Assert.Equal("example-collection", brand.Brand!.Slug);
        Assert.Null(brand.Brand.WorldwidePageUrl);
        Assert.Equal("80 USD", brand.FromPrice!.ToString());
        Assert.Equal("PT", brand.Countries[0].Code);
        Assert.Single(brand.Hotels);

        var comparison = await Check(
            "compare_hotels",
            """{"hotel_ids":["h_example_001","h_example_002"],"check_in":"2027-05-12","check_out":"2027-05-15"}""",
            () => _client.CompareHotelsAsync(new()
            {
                HotelIds = ["h_example_001", "h_example_002"], CheckIn = "2027-05-12", CheckOut = "2027-05-15",
            }));
        Assert.Equal(2, comparison.Comparison.Count);
        Assert.Null(comparison.Comparison[1].CheapestRefundableTotal);
        Assert.Equal("h_example_002", comparison.Winners["cheapest"]);
        Assert.Equal(["Free WiFi"], comparison.SharedAmenities);

        var flexible = await Check(
            "search_flexible_dates",
            """{"earliest_check_in":"2027-05-01","latest_check_out":"2027-05-31","hotel_id":"h_example_001","nights":3}""",
            () => _client.SearchFlexibleDatesAsync(new()
            {
                EarliestCheckIn = "2027-05-01", LatestCheckOut = "2027-05-31", HotelId = "h_example_001", Nights = 3,
            }));
        Assert.Equal("hotel", flexible.Mode);
        Assert.Equal(30m, flexible.Results[0].SavingsVsMedian);
        Assert.Equal(330m, flexible.MedianTotal);

        var weekends = await Check("find_cheapest_weekends", """{"destination":"Lisbon","weeks":8}""",
            () => _client.FindCheapestWeekendsAsync(new() { Destination = "Lisbon", Weeks = 8 }));
        Assert.Equal("Lisbon", weekends.Destination);
        Assert.Equal("Portugal", weekends.Country);
        Assert.Equal("180 USD", weekends.Weekends[0].Price!.ToString());
        Assert.Equal(20.0, weekends.Weekends[0].SavingPct);

        var link = await Check(
            "get_booking_link",
            """{"offer_id":"0123456789abcdef01234567","source_context":"github-csharp"}""",
            () => _client.GetBookingLinkAsync(new() { OfferId = "0123456789abcdef01234567" }));
        Assert.Equal(link.Url, link.Link!.Url);
        Assert.Equal("Double Room", link.Link.RoomName);
        Assert.Equal("0123456789abcdef01234567", link.Offer!.OfferId);
        Assert.Null(link.Destination);
        Assert.True(link.Revalidate);
        Assert.Equal(JsonValueKind.Object, link.Stay!.Value.ValueKind);

        Assert.Equal(OboTravelDefaults.ToolNames.ToHashSet(), _seen);
    }

    // -------------------------------------------------------------------------
    // Argument names: the properties of every request record, by their wire
    // names, equal the schema in tools_list.json; and a request with every
    // property set sends exactly them.
    // -------------------------------------------------------------------------

    private static readonly Dictionary<string, Type> RequestTypes = new()
    {
        ["search_destinations"] = typeof(SearchDestinationsRequest),
        ["search_hotels"] = typeof(SearchHotelsRequest),
        ["get_hotel_details"] = typeof(GetHotelDetailsRequest),
        ["get_hotel_offers"] = typeof(GetHotelOffersRequest),
        ["get_offer_policies"] = typeof(GetOfferPoliciesRequest),
        ["get_price_calendar"] = typeof(GetPriceCalendarRequest),
        ["find_deals"] = typeof(FindDealsRequest),
        ["plan_trips"] = typeof(PlanTripsRequest),
        ["get_trip_ideas"] = typeof(GetTripIdeasRequest),
        ["list_brand_hotels"] = typeof(ListBrandHotelsRequest),
        ["compare_hotels"] = typeof(CompareHotelsRequest),
        ["search_flexible_dates"] = typeof(SearchFlexibleDatesRequest),
        ["find_cheapest_weekends"] = typeof(FindCheapestWeekendsRequest),
        ["get_booking_link"] = typeof(GetBookingLinkRequest),
    };

    private static Dictionary<string, HashSet<string>> Schemas() =>
        MockMcpServer.Fixture("tools_list")["tools"]!.AsArray().ToDictionary(
            t => t!["name"]!.GetValue<string>(),
            t => t!["inputSchema"]!["properties"]!.AsObject().Select(p => p.Key).ToHashSet());

    private static HashSet<string> WireNames(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.SetMethod is not null)
            .Select(p => JsonNamingPolicy.SnakeCaseLower.ConvertName(p.Name))
            .ToHashSet();

    [Fact]
    public void TheArgumentNamesOfEveryRequestRecordEqualTheServerSchemas()
    {
        var schemas = Schemas();
        Assert.Equal(OboTravelDefaults.ToolNames.ToHashSet(), schemas.Keys.ToHashSet());
        Assert.Equal(OboTravelDefaults.ToolNames.ToHashSet(), RequestTypes.Keys.ToHashSet());
        foreach (var (tool, type) in RequestTypes)
        {
            Assert.True(schemas[tool].SetEquals(WireNames(type)),
                $"{type.Name}: {string.Join(",", WireNames(type).Order())} vs {string.Join(",", schemas[tool].Order())}");
        }
    }

    [Fact]
    public async Task EveryMethodWithEveryArgumentSendsExactlyItsSchemaNames()
    {
        Rooms rooms = 1;
        var calls = new Dictionary<string, Func<Task>>
        {
            ["search_destinations"] = () => _client.SearchDestinationsAsync(new()
            {
                Query = "Lisbon", Country = "PT", Latitude = 38.7, Longitude = -9.1, Limit = 3,
            }),
            ["search_hotels"] = () => _client.SearchHotelsAsync(new()
            {
                CheckIn = "2027-05-12", CheckOut = "2027-05-15", Destination = "Lisbon", DestinationId = "d1",
                Latitude = 38.7, Longitude = -9.1, MaxDistanceKm = 5, MinStars = 3, StarRatings = [4, 5],
                MaxTotalPrice = 900, MinTotalPrice = 100, GuestRatingMin = 8, MealPlan = "breakfast",
                RefundableOnly = true, HotelName = "Harbour", Brand = "Example Collection", Neighborhood = "Alfama",
                Amenities = ["pool"], Currency = "EUR", Country = "PT", Sort = "rating", Limit = 10, Offset = 0,
                Adults = 2, Children = 1, ChildrenAges = [7], Rooms = rooms,
            }),
            ["get_hotel_details"] = () => _client.GetHotelDetailsAsync(new() { HotelId = "h1" }),
            ["get_hotel_offers"] = () => _client.GetHotelOffersAsync(new()
            {
                HotelId = "h1", CheckIn = "2027-05-12", CheckOut = "2027-05-15", Adults = 2, Children = 1,
                ChildrenAges = [7], Rooms = rooms, Currency = "EUR", RefundableOnly = true, MealPlan = "breakfast",
            }),
            ["get_offer_policies"] = () => _client.GetOfferPoliciesAsync(new() { OfferId = "0123456789abcdef01234567", Currency = "EUR" }),
            ["get_price_calendar"] = () => _client.GetPriceCalendarAsync(new()
            {
                HotelId = "h1", StartDate = "2027-05-01", EndDate = "2027-05-05", Adults = 2, Currency = "EUR",
            }),
            ["find_deals"] = () => _client.FindDealsAsync(new()
            {
                Destination = "Lisbon", Nights = 2, Adults = 2, Children = 1, ChildrenAges = [7], Rooms = rooms, Currency = "EUR",
            }),
            ["plan_trips"] = () => _client.PlanTripsAsync(new()
            {
                Budget = 1000, Currency = "EUR", Travellers = 2, Children = 1, ChildAges = [7], Rooms = 1, Nights = 3,
                When = "next_month", MinStars = 4, FlexNights = true, Board = "breakfast", RefundableOnly = true,
                Vibes = ["beach"], Destinations = ["Lisbon"], NearLat = 38.7, NearLng = -9.1, RadiusKm = 150,
                NearLabel = "Lisbon", FreeText = "quiet",
            }),
            ["get_trip_ideas"] = () => _client.GetTripIdeasAsync(new() { Theme = "beach" }),
            ["list_brand_hotels"] = () => _client.ListBrandHotelsAsync(new()
            {
                Brand = "Example Collection", Country = "PT", Region = "europe", Currency = "EUR",
            }),
            ["compare_hotels"] = () => _client.CompareHotelsAsync(new()
            {
                HotelIds = ["h1", "h2"], CheckIn = "2027-05-12", CheckOut = "2027-05-15", Adults = 2, Children = 1,
                ChildrenAges = [7], Rooms = rooms, Currency = "EUR", RefundableOnly = true, MealPlan = "breakfast",
                Latitude = 38.7, Longitude = -9.1, PointLabel = "Old town",
            }),
            ["search_flexible_dates"] = () => _client.SearchFlexibleDatesAsync(new()
            {
                EarliestCheckIn = "2027-05-01", LatestCheckOut = "2027-05-31", HotelId = "h1", HotelToken = "h1",
                Destination = "Lisbon", DestinationId = "d1", Nights = 3, Adults = 2, Children = 1, ChildrenAges = [7],
                Rooms = rooms, Currency = "EUR", MaxTotalPrice = 900, WeekendsOnly = true, MinStars = 3, GuestRatingMin = 8,
            }),
            ["find_cheapest_weekends"] = () => _client.FindCheapestWeekendsAsync(new()
            {
                Destination = "Lisbon", DestinationId = "d1", Weeks = 8, Currency = "EUR",
            }),
            ["get_booking_link"] = () => _client.GetBookingLinkAsync(new()
            {
                OfferId = "0123456789abcdef01234567", HotelId = "h1", HotelToken = "h1", Destination = "Lisbon",
                DestinationId = "d1", CheckIn = "2027-05-12", CheckOut = "2027-05-15", Adults = 2, Children = 1,
                ChildrenAges = [7], Rooms = rooms, Currency = "EUR", SourceContext = "my-app",
            }),
        };
        var schemas = Schemas();
        Assert.Equal(OboTravelDefaults.ToolNames.ToHashSet(), calls.Keys.ToHashSet());
        foreach (var (tool, call) in calls)
        {
            _mock.Reset();
            await call();
            var sent = _mock.OnlyRequest().Arguments.Select(p => p.Key).ToHashSet();
            Assert.True(schemas[tool].SetEquals(sent), $"names sent by {tool}: {string.Join(",", sent.Order())}");
        }
    }

    // -------------------------------------------------------------------------
    // Nulls, explicit false and 0, rooms, source context
    // -------------------------------------------------------------------------

    [Fact]
    public async Task NullsAreLeftOutAndFalseAndZeroAreKept()
    {
        await _client.SearchHotelsAsync(new() { CheckIn = "2027-05-12", CheckOut = "2027-05-15" });
        JsonEqual("""{"check_in":"2027-05-12","check_out":"2027-05-15"}""", _mock.OnlyRequest().Arguments);

        _mock.Reset();
        await _client.SearchHotelsAsync(new()
        {
            CheckIn = "2027-05-12", CheckOut = "2027-05-15", RefundableOnly = false, MinStars = 0, Offset = 0,
            Latitude = 0, Longitude = 0, Children = 0,
        });
        JsonEqual(
            """{"check_in":"2027-05-12","check_out":"2027-05-15","refundable_only":false,"min_stars":0,"offset":0,"latitude":0,"longitude":0,"children":0}""",
            _mock.OnlyRequest().Arguments);
    }

    [Fact]
    public async Task RoomsAsAList()
    {
        await _client.GetHotelOffersAsync(new()
        {
            HotelId = "h_example_001", CheckIn = "2027-05-12", CheckOut = "2027-05-15",
            Rooms = Rooms.Of(new RoomSpec(2, [7]), new RoomSpec(1)),
        });
        JsonEqual("""[{"adults":2,"children":[7]},{"adults":1}]""", _mock.OnlyRequest().Arguments["rooms"]);
    }

    private async Task<string?> SentContext(OboTravelClient client, GetBookingLinkRequest request)
    {
        _mock.Reset();
        await client.GetBookingLinkAsync(request);
        return _mock.OnlyRequest().Arguments["source_context"]?.GetValue<string>();
    }

    [Fact]
    public async Task SourceContextDefaultOverrideAndOff()
    {
        Assert.Equal("github-csharp", await SentContext(_client, new() { HotelId = "h1" }));
        Assert.Equal("call.ctx", await SentContext(_client, new() { HotelId = "h1", SourceContext = "call.ctx" }));
        Assert.Null(await SentContext(_client, new() { HotelId = "h1", SourceContext = "" }));
        Assert.False(_mock.OnlyRequest().Arguments.ContainsKey("source_context"));

        _mock.Reset();
        await _client.GetBookingLinkAsync();
        Assert.Equal("github-csharp", _mock.OnlyRequest().Arguments["source_context"]!.GetValue<string>());

        using var mine = NewClient(_mock.Url, sourceContext: "my-app");
        Assert.Equal("my-app", await SentContext(mine, new() { HotelId = "h1" }));
        using var off = NewClient(_mock.Url, sourceContext: null);
        Assert.Null(await SentContext(off, new() { HotelId = "h1" }));
        Assert.False(_mock.OnlyRequest().Arguments.ContainsKey("source_context"));
        Assert.Equal("override", await SentContext(off, new() { HotelId = "h1", SourceContext = "override" }));

        // Only get_booking_link sends it.
        _mock.Reset();
        await _client.FindCheapestWeekendsAsync(new() { Destination = "Lisbon" });
        Assert.False(_mock.OnlyRequest().Arguments.ContainsKey("source_context"));
    }

    [Fact]
    public async Task TheRequestRecordIsNotChanged()
    {
        var request = new GetBookingLinkRequest { HotelId = "h1" };
        await _client.GetBookingLinkAsync(request);
        Assert.Null(request.SourceContext);

        var arguments = new JsonObject { ["theme"] = "beach" };
        await _client.CallToolAsync("get_trip_ideas", arguments);
        await _client.CallToolAsync("get_trip_ideas", arguments);
        Assert.Null(arguments.Parent);
    }
}
