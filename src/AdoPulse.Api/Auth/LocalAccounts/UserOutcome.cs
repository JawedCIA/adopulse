using AdoPulse.Data;

namespace AdoPulse.Api.Auth.LocalAccounts;

/// <summary>The result of a change to a local account: saved, invalid, missing, stale, or refused by a rule.</summary>
public sealed class UserOutcome
{
    private UserOutcome()
    {
    }

    public AppUser? User { get; private init; }

    public Dictionary<string, string[]>? Errors { get; private init; }

    public bool IsNotFound { get; private init; }

    public bool IsConflict { get; private init; }

    /// <summary>Why a rule (self-protection, the last Admin) refused the change.</summary>
    public string? Refusal { get; private init; }

    public static UserOutcome Saved(AppUser user) => new() { User = user };

    public static UserOutcome Invalid(Dictionary<string, string[]> errors) => new() { Errors = errors };

    public static UserOutcome NotFound() => new() { IsNotFound = true };

    public static UserOutcome Conflict() => new() { IsConflict = true };

    public static UserOutcome Refused(string reason) => new() { Refusal = reason };
}
