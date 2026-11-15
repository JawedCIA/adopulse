namespace AdoPulse.Api.Security;

/// <summary>Section RateLimiting: a fixed window per user (per IP when anonymous).</summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public int PermitLimit { get; set; } = 600;

    public int WindowSeconds { get; set; } = 60;
}
