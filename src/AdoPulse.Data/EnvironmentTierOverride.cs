namespace AdoPulse.Data;

/// <summary>
/// An environment name an Admin moved from its default tier (F-068), for one connection. Names are matched ignoring
/// case through <see cref="NameKey"/>; names without a change keep their default tier.
/// </summary>
public sealed class EnvironmentTierOverride
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    /// <summary>The name in upper case (invariant), unique per connection.</summary>
    public required string NameKey { get; set; }

    /// <summary>The name as it was shown when the change was saved.</summary>
    public required string Name { get; set; }

    /// <summary>Development, Test, Staging, Production, or Other.</summary>
    public required string Tier { get; set; }
}

/// <summary>
/// The environment tier set of one connection (F-068): its version changes on every save, so an Admin saving a list
/// loaded before someone else's change is refused instead of silently overwriting it.
/// </summary>
public sealed class EnvironmentTierSet
{
    public Guid ProfileId { get; set; }

    public Guid Version { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public required string UpdatedBy { get; set; }
}
