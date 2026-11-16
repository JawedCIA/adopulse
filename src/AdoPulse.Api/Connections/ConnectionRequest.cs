namespace AdoPulse.Api.Connections;

/// <summary>
/// Create or update a connection profile. <see cref="Secret"/> is write-only: leave it empty to keep
/// the stored one, or set <see cref="ClearSecret"/> to remove it. Updates and deletes need <see cref="Version"/>.
/// </summary>
public sealed record ConnectionRequest(
    string? Name,
    string? Kind,
    string? BaseUrl,
    IReadOnlyList<string>? Collections,
    string? ApiVersion,
    string? AuthMode,
    string? Secret,
    bool ClearSecret,
    string? TrustedCaBundlePath,
    Guid? Version,
    string? Username = null);
