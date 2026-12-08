using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace OneBookingOnline.OboTravel;

/// <summary>
/// Registers one <see cref="OboTravelClient"/> as a singleton in an <see cref="IServiceCollection"/>.
/// </summary>
/// <remarks>
/// <para>
/// The client is built by the container the first time it is asked for, with
/// <see cref="OboTravelClient(OboTravelOptions)"/>: its own <see cref="SocketsHttpHandler"/> with
/// redirects and cookies off, exactly as when you build it yourself. No
/// <c>IHttpClientFactory</c> is involved. The options are checked at that moment: a setting
/// that is not valid throws <see cref="ArgumentException"/> with a fixed text that never repeats
/// the key. The container disposes the client when it is disposed itself.
/// </para>
/// <para>
/// The registration uses <c>TryAddSingleton</c>: when an <see cref="OboTravelClient"/> is already
/// registered, a second call changes nothing.
/// </para>
/// </remarks>
public static class OboTravelServiceCollectionExtensions
{
    /// <summary>Registers a client of the public endpoint with the default settings.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddOboTravel(this IServiceCollection services) =>
        services.AddOboTravel(_ => new OboTravelOptions());

    /// <summary>Registers a client with the given settings.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="options">The settings; they are checked when the client is first built.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddOboTravel(this IServiceCollection services, OboTravelOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return services.AddOboTravel(_ => options);
    }

    /// <summary>
    /// Registers a client whose settings come from <paramref name="options"/>, called once,
    /// when the client is first built. Read your configuration there, for example
    /// <c>sp =&gt; new OboTravelOptions { ApiKey = sp.GetRequiredService&lt;IConfiguration&gt;()["OboTravel:ApiKey"] }</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="options">Builds the settings from the service provider.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddOboTravel(this IServiceCollection services, Func<IServiceProvider, OboTravelOptions> options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        services.TryAddSingleton(provider =>
            new OboTravelClient(options(provider) ?? throw new ArgumentException("the options factory returned null", nameof(options))));
        return services;
    }
}
