namespace AdoPulse.Api.Security;

/// <summary>Section RateLimiting: a fixed window per user (per IP when anonymous).</summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public int PermitLimit { get; set; } = 600;

    public int WindowSeconds { get; set; } = 60;

    /// <summary>Test connection calls per user per window: each one reaches out to Azure DevOps.</summary>
    public int ConnectionTestPermitLimit { get; set; } = 10;

    public const string ConnectionTestPolicy = "connection-test";

    /// <summary>Access page reads per user per window (F-052): each one may reach out to Azure DevOps.</summary>
    public int AccessPermitLimit { get; set; } = 30;

    public const string AccessPolicy = "access";
}
