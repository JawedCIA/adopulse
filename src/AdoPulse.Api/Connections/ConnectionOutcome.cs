using AdoPulse.Data;

namespace AdoPulse.Api.Connections;

/// <summary>The result of a profile change: saved, invalid (with field errors), not found, or conflicting.</summary>
public sealed record ConnectionOutcome(ConnectionProfile? Profile, Dictionary<string, string[]>? Errors, bool IsNotFound, bool IsConflict)
{
    public static ConnectionOutcome Saved(ConnectionProfile profile) => new(profile, null, false, false);

    public static ConnectionOutcome Invalid(Dictionary<string, string[]> errors) => new(null, errors, false, false);

    public static ConnectionOutcome NotFound() => new(null, null, true, false);

    public static ConnectionOutcome Conflict() => new(null, null, false, true);
}
