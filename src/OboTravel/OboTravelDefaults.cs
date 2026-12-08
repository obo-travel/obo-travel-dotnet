namespace OneBookingOnline.OboTravel;

/// <summary>Constants of this library and of the public MCP server.</summary>
public static class OboTravelDefaults
{
    /// <summary>The version of this library.</summary>
    public const string Version = "0.1.0";

    /// <summary>The public MCP endpoint.</summary>
    public const string BaseUrl = "https://onebookingonline.com/mcp";

    /// <summary>The User-Agent header sent unless told otherwise.</summary>
    public const string UserAgent = "obo-travel-csharp/" + Version;

    /// <summary>What <see cref="OboTravelClient.GetBookingLinkAsync"/> sends as <c>source_context</c> unless told otherwise.</summary>
    public const string SourceContext = "github-csharp";

    /// <summary>The largest answer the client reads by default: 8 MB.</summary>
    public const long MaxResponseBytes = 8L * 1024 * 1024;

    /// <summary>The time one call may take by default, from sending to the last byte of the answer.</summary>
    public static TimeSpan Timeout { get; } = TimeSpan.FromSeconds(30);

    /// <summary>The MCP protocol versions the server speaks, newest first.</summary>
    public static IReadOnlyList<string> ProtocolVersions { get; } = ["2025-06-18", "2025-03-26", "2024-11-05"];

    /// <summary>The 14 public tools this client has a method for, by their wire name.</summary>
    public static IReadOnlyList<string> ToolNames { get; } =
    [
        "search_destinations",
        "search_hotels",
        "get_hotel_details",
        "get_hotel_offers",
        "get_offer_policies",
        "get_price_calendar",
        "find_deals",
        "plan_trips",
        "get_trip_ideas",
        "list_brand_hotels",
        "compare_hotels",
        "search_flexible_dates",
        "find_cheapest_weekends",
        "get_booking_link",
    ];

    private static readonly HashSet<string> LiveTools =
    [
        "search_hotels",
        "get_hotel_offers",
        "get_offer_policies",
        "get_price_calendar",
        "find_deals",
        "plan_trips",
        "compare_hotels",
        "search_flexible_dates",
    ];

    /// <summary>
    /// True when a tool runs a live price search, which counts against the live limits.
    /// The other tools answer from data the site already holds (a landmark lookup in
    /// search_destinations can still count as one live call).
    /// </summary>
    /// <param name="toolName">The wire name of a tool, such as <c>search_hotels</c>.</param>
    public static bool IsLiveTool(string toolName) => LiveTools.Contains(toolName);
}
