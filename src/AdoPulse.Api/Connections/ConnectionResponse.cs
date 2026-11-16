namespace AdoPulse.Api.Connections;

/// <summary>A profile as Admins see it. The secret itself is never included, only whether one is stored.</summary>
public sealed record ConnectionResponse(
    Guid Id,
    string Name,
    string Kind,
    string BaseUrl,
    IReadOnlyList<string> Collections,
    string ApiVersion,
    string AuthMode,
    bool HasSecret,
    string? TrustedCaBundlePath,
    IReadOnlyList<string> Capabilities,
    Guid Version,
    string? Username,
    DateTimeOffset? ProbedAt,
    string? ProbeSummary,
    IReadOnlyList<ProbeAreaResponse> ProbeAreas);

/// <summary>One area the capability probe checked: available, notPermitted, or notAvailable.</summary>
public sealed record ProbeAreaResponse(string Area, string Status);
