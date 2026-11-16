namespace AdoPulse.Api.Connections;

/// <summary>One seeded profile. <see cref="Secret"/> must come from configuration such as an environment variable.</summary>
public sealed class SeedProfile
{
    public string? Name { get; set; }

    public string? Kind { get; set; }

    public string? BaseUrl { get; set; }

    public IList<string> Collections { get; } = [];

    public string? ApiVersion { get; set; } = "7.0";

    public string? AuthMode { get; set; }

    /// <summary>The Windows account for WindowsCredentials, as DOMAIN\user or user@domain.</summary>
    public string? Username { get; set; }

    public string? Secret { get; set; }

    public string? TrustedCaBundlePath { get; set; }
}
