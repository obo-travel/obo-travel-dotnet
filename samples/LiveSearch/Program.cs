// Run this by hand only: it is a live price search and counts against the live limits.
//
// It finds a destination, runs one live hotel search for it and prints the
// first results with their links. Nothing here calls again or waits. The
// personal key is optional and read from OBO_KEY by this sample, not by the
// library.

using System.Globalization;
using OneBookingOnline.OboTravel;

using var client = new OboTravelClient(new OboTravelOptions { ApiKey = Environment.GetEnvironmentVariable("OBO_KEY") });
try
{
    var found = await client.SearchDestinationsAsync(new() { Query = "Lisbon" });
    if (found.Candidates is not [var place, ..])
    {
        Console.WriteLine("No destination found.");
        return 0;
    }

    var checkIn = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(2);
    var hotels = await client.SearchHotelsAsync(new()
    {
        CheckIn = checkIn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        CheckOut = checkIn.AddDays(3).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DestinationId = place.DestinationId,
        Adults = 2,
        Limit = 5,
    });
    foreach (var hotel in hotels.Results)
    {
        Console.WriteLine($"{hotel.Name}  {hotel.Price?.ToString() ?? "no price"}");
        Console.WriteLine($"    {hotel.BookingUrl}");
    }

    return 0;
}
catch (OboTravelException e)
{
    var hint = e.IsRetryable ? $" (you may try again later, server hint {e.RetryAfter})" : "";
    Console.Error.WriteLine($"{e.Message}{hint}");
    return 1;
}
