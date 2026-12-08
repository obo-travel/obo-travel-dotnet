global using Xunit;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OneBookingOnline.OboTravel.Tests;

internal static class TestSupport
{
    /// <summary>An obviously fake key.</summary>
    public const string Key = "fake-key-for-tests-only";

    public static OboTravelClient NewClient(
        string baseUrl,
        string? apiKey = null,
        TimeSpan? timeout = null,
        long maxResponseBytes = OboTravelDefaults.MaxResponseBytes,
        string? sourceContext = OboTravelDefaults.SourceContext,
        string? userAgent = OboTravelDefaults.UserAgent) =>
        new(new OboTravelOptions
        {
            BaseUrl = baseUrl,
            ApiKey = apiKey,
            Timeout = timeout ?? OboTravelDefaults.Timeout,
            MaxResponseBytes = maxResponseBytes,
            SourceContext = sourceContext,
            UserAgent = userAgent,
        });

    /// <summary>A tools/call answer with the given structured content.</summary>
    public static string ToolAnswer(string structured) =>
        """{"jsonrpc":"2.0","id":1,"result":{"content":[{"type":"text","text":"see structuredContent"}],"structuredContent":""" +
        structured + ""","isError":false,"_meta":{"correlation_id":"corr_test"}}}""";

    /// <summary>A canonical text of JSON where numbers compare by value, so 3 and 3.0 are equal.</summary>
    public static string Canonical(JsonNode? node) => node switch
    {
        null => "null",
        JsonObject o => "{" + string.Join(",", o.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => JsonSerializer.Serialize(p.Key) + ":" + Canonical(p.Value))) + "}",
        JsonArray a => "[" + string.Join(",", a.Select(Canonical)) + "]",
        JsonValue v when v.GetValueKind() == JsonValueKind.Number =>
            decimal.Parse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture).ToString("0.############", CultureInfo.InvariantCulture),
        _ => node.ToJsonString(),
    };

    public static void JsonEqual(string expected, JsonNode? actual, string? because = null) =>
        Assert.True(
            Canonical(JsonNode.Parse(expected)) == Canonical(actual),
            $"{because}: want {Canonical(JsonNode.Parse(expected))}, got {Canonical(actual)}");

    public static void JsonEqual(JsonNode expected, JsonElement actual, string? because = null) =>
        Assert.True(
            Canonical(expected) == Canonical(JsonNode.Parse(actual.GetRawText())),
            $"{because}: the raw answer differs from the fixture");

    /// <summary>Runs <paramref name="call"/> and returns the exception of type <typeparamref name="T"/> it throws.</summary>
    public static async Task<T> Fails<T>(Func<Task> call)
        where T : OboTravelException
    {
        try
        {
            await call();
        }
        catch (OboTravelException e)
        {
            return Assert.IsType<T>(e);
        }

        Assert.Fail("no exception");
        return null!;
    }

    /// <summary>A port nothing listens on: a listener took it and gave it back.</summary>
    public static int FreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
