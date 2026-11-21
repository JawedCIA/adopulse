using System.Collections.Concurrent;
using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Http;
using AdoPulse.Data;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Connections;

/// <summary>
/// Supplies the socket-level handler for a connection. The default returns null, so the client builds
/// its own (AdoTransport); tests register a stand-in for Azure DevOps here.
/// </summary>
public interface IAdoTransportProvider
{
    HttpMessageHandler? Create(AdoConnection connection);
}

public sealed class DefaultAdoTransportProvider : IAdoTransportProvider
{
    public HttpMessageHandler? Create(AdoConnection connection) => null;
}

/// <summary>Section AzureDevOps:Client: limits for every call to Azure DevOps.</summary>
public sealed class AdoClientSettings
{
    public const string SectionName = "AzureDevOps:Client";

    public int TimeoutSeconds { get; set; } = 30;

    public int MaxResponseMegabytes { get; set; } = 16;
}

/// <summary>
/// Builds clients for profiles. Keeps one circuit breaker per profile for the life of the app, so
/// repeated failures are remembered across clients and a struggling server is given a rest, and
/// reports every request to <see cref="AdoPulse.Collector.Platform.PlatformMetrics"/> (F-051).
/// </summary>
public sealed class AdoClients(
    IOptions<AdoClientSettings> settings, TimeProvider time, IAdoTransportProvider transports, AdoPulse.Collector.Platform.PlatformMetrics metrics)
{
    private readonly ConcurrentDictionary<Guid, CircuitBreaker> _breakers = new();

    /// <summary>The breaker shared by every client for this profile, or null before the first client.</summary>
    public CircuitBreaker? BreakerFor(Guid profileId) => _breakers.GetValueOrDefault(profileId);

    public AdoClient Create(ConnectionProfile profile, string? secret)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var options = new AdoClientOptions
        {
            Timeout = TimeSpan.FromSeconds(settings.Value.TimeoutSeconds),
            MaxResponseBytes = settings.Value.MaxResponseMegabytes * 1024L * 1024L,
        };
        var connection = new AdoConnection
        {
            BaseUrl = new Uri(profile.BaseUrl),
            AuthMode = profile.AuthMode switch
            {
                "Pat" => AdoAuthMode.Pat,
                "WindowsCredentials" => AdoAuthMode.WindowsCredentials,
                _ => AdoAuthMode.Integrated,
            },
            Username = profile.Username,
            Secret = secret,
            TrustedCaBundlePath = profile.TrustedCaBundlePath,
            ApiVersion = profile.ApiVersion,
        };
        var breaker = _breakers.GetOrAdd(profile.Id, _ => new CircuitBreaker(time, options.BreakerThreshold, options.BreakerOpenFor));
        // Every request is measured for the Platform page (F-051).
        return AdoClient.Create(connection, options, time, breaker, transports.Create(connection), observer: metrics.For(profile.Id));
    }
}
