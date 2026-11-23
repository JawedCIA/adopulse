using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Environments;

/// <summary>
/// Environment tiers (F-068) and delivery order by name (F-067). The tiers are a fixed ordered set, Development, Test,
/// Staging, Production, and Other. A name's default tier comes from its words, ignoring case: dev or development is
/// Development; test, testing, qa, or sit Test; uat, staging, stage, stg, preprod, pre-prod, or ppe Staging; prod,
/// production, prd, or live Production; anything else Other. An Admin can move a name to another tier
/// (<see cref="EnvironmentTierOverride"/>); <see cref="Resolver"/> applies those changes.
/// </summary>
public static class EnvironmentTiers
{
    public const string Development = "Development";
    public const string Test = "Test";
    public const string Staging = "Staging";
    public const string Production = "Production";
    public const string Other = "Other";

    private static readonly string[] _all = [Development, Test, Staging, Production, Other];

    /// <summary>The tiers in delivery order.</summary>
    public static IReadOnlyList<string> All => _all;

    // Name words in delivery order; the groups map to tiers through _groupTier.
    private static readonly string[][] _groups =
    [
        ["dev", "development"],
        ["test", "testing", "qa", "sit"],
        ["uat"],
        ["staging", "stage", "stg"],
        ["preprod", "pre-prod", "ppe"],
        ["prod", "production", "prd", "live"],
    ];

    private static readonly string[] _groupTier = [Development, Test, Staging, Staging, Staging, Production];

    /// <summary>A name's place by its words, finer than its tier (uat before staging before preprod); names that match none come after all.</summary>
    public static int Of(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var whole = name.ToLowerInvariant();
        var words = whole.Split([' ', '-', '_', '.', '/'], StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        for (var group = 0; group < _groups.Length; group++)
        {
            if (_groups[group].Any(part => words.Contains(part) || whole == part || (part.Contains('-', StringComparison.Ordinal) && whole.Contains(part, StringComparison.Ordinal))))
            {
                return group;
            }
        }
        return _groups.Length;
    }

    /// <summary>A name's tier before any Admin change.</summary>
    public static string DefaultOf(string name)
    {
        var group = Of(name);
        return group < _groupTier.Length ? _groupTier[group] : Other;
    }

    /// <summary>A tier's place in delivery order.</summary>
    public static int Rank(string tier) => Array.IndexOf(_all, tier) is var index and >= 0 ? index : _all.Length;

    /// <summary>The key a name is matched by: upper case, invariant.</summary>
    public static string Key(string name) => name.ToUpperInvariant();

    /// <summary>The tiers of one connection: its Admin's changes over the defaults.</summary>
    public sealed class Resolver(IReadOnlyDictionary<string, string> changes)
    {
        public string TierOf(string name) => changes.TryGetValue(Key(name), out var tier) ? tier : DefaultOf(name);

        public static async Task<Resolver> LoadAsync(AdoPulseDbContext db, Guid profileId, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(db);
            var changes = await db.EnvironmentTierOverrides.AsNoTracking()
                .Where(change => change.ProfileId == profileId)
                .ToDictionaryAsync(change => change.NameKey, change => change.Tier, cancellationToken);
            return new Resolver(changes);
        }
    }
}
