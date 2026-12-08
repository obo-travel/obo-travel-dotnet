// Quickstart: catalogue tools only, no live price search.
//
// Resolves "Lisbon" to a destination, prints the lowest priced upcoming
// weekends and the search link. Pass links on exactly as received.
//
//   --base-url URL   another MCP endpoint (the tests point it at a mock)

using OneBookingOnline.OboTravel;

namespace OneBookingOnline.OboTravel.Samples.Quickstart;

/// <summary>The quickstart sample.</summary>
public static class Program
{
    /// <summary>Runs the sample and writes to the console.</summary>
    public static Task<int> Main(string[] args) => RunAsync(args, Console.Out, Console.Error);

    /// <summary>Runs the sample; the tests call this with their own writers.</summary>
    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error)
    {
        var flag = Array.IndexOf(args, "--base-url");
        var baseUrl = flag >= 0 && flag + 1 < args.Length ? args[flag + 1] : OboTravelDefaults.BaseUrl;
        using var client = new OboTravelClient(new OboTravelOptions { BaseUrl = baseUrl });

        try
        {
            var found = await client.SearchDestinationsAsync(new() { Query = "Lisbon", Limit = 3 });
            if (found.Candidates is not [var place, ..])
            {
                output.WriteLine("No destination found.");
                return 0;
            }

            output.WriteLine($"Destination: {place.Name} ({place.DestinationId})");

            // Indicative totals from tracked prices: confirm with SearchHotelsAsync.
            var weekends = await client.FindCheapestWeekendsAsync(new() { DestinationId = place.DestinationId, Weeks = 8 });
            foreach (var weekend in weekends.Weekends)
            {
                output.WriteLine($"  {weekend.CheckIn} to {weekend.CheckOut}: {weekend.Price?.ToString() ?? "no price"}");
            }

            if (place.SearchUrl is { } link)
            {
                output.WriteLine($"Search link: {link}");
            }

            return 0;
        }
        catch (OboTravelException e)
        {
            var hint = e.IsRetryable ? $" (you may try again later, server hint {e.RetryAfter})" : "";
            error.WriteLine($"{e.Message}{hint}");
            return 1;
        }
    }
}
