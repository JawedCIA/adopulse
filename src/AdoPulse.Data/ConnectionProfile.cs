namespace AdoPulse.Data;

/// <summary>One Azure DevOps target (docs/ARCHITECTURE.md, Connection profiles).</summary>
public sealed class ConnectionProfile
{
    public Guid Id { get; set; }

    /// <summary>Unique, case-insensitively. Shown in the connection selector.</summary>
    public required string Name { get; set; }

    /// <summary>"Server" or "Services".</summary>
    public required string Kind { get; set; }

    /// <summary>Absolute URL without a trailing slash, credentials, query, or fragment.</summary>
    public required string BaseUrl { get; set; }

    /// <summary>Collection names (the organization name for Services).</summary>
    public List<string> Collections { get; set; } = [];

    public required string ApiVersion { get; set; }

    /// <summary>"Integrated", "Pat", or "WindowsCredentials".</summary>
    public required string AuthMode { get; set; }

    /// <summary>The Windows account for WindowsCredentials, as DOMAIN\user or user@domain; null otherwise.</summary>
    public string? Username { get; set; }

    /// <summary>The secret, encrypted with ASP.NET Data Protection. Never returned by the API.</summary>
    public string? ProtectedSecret { get; set; }

    /// <summary>Optional PEM bundle for an internal CA, used by the typed client (F-021).</summary>
    public string? TrustedCaBundlePath { get; set; }

    /// <summary>Areas the instance supports, set by the capability probe (F-021).</summary>
    public List<string> Capabilities { get; set; } = [];

    /// <summary>When the capability probe last ran; null if it never has.</summary>
    public DateTimeOffset? ProbedAt { get; set; }

    /// <summary>A short, secret-free outcome of the last probe, shown in Settings.</summary>
    public string? ProbeSummary { get; set; }

    /// <summary>Each probed area and its status, from the last probe.</summary>
    public List<ProbeArea> ProbeAreas { get; set; } = [];

    /// <summary>Changes on every save; a stale value means someone else saved first.</summary>
    public Guid Version { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
