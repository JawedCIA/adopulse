namespace AdoPulse.Api.Connections;

/// <summary>Section Connections: profiles created at startup for unattended installs.</summary>
public sealed class ConnectionSeedOptions
{
    public const string SectionName = "Connections";

    public IList<SeedProfile> Seed { get; } = [];
}
