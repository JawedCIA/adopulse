namespace AdoPulse.Api.Environments;

/// <summary>
/// Where an environment's name places it in delivery order (F-067): dev, then test or qa or sit, uat, staging,
/// preprod or ppe, prod or live, then the rest. Used to order YAML environments, which have no order in Azure DevOps,
/// and to find production environments for the Overview (F-037).
/// </summary>
public static class EnvironmentTiers
{
    private static readonly string[][] _tiers =
    [
        ["dev", "development"],
        ["test", "testing", "qa", "sit"],
        ["uat"],
        ["staging", "stage", "stg"],
        ["preprod", "pre-prod", "ppe"],
        ["prod", "production", "prd", "live"],
    ];

    /// <summary>The production tier.</summary>
    public const int Production = 5;

    /// <summary>A name's tier: the first one of whose words it contains; names that match none come after all.</summary>
    public static int Of(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var whole = name.ToLowerInvariant();
        var words = whole.Split([' ', '-', '_', '.', '/'], StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        for (var tier = 0; tier < _tiers.Length; tier++)
        {
            if (_tiers[tier].Any(part => words.Contains(part) || whole == part || (part.Contains('-', StringComparison.Ordinal) && whole.Contains(part, StringComparison.Ordinal))))
            {
                return tier;
            }
        }
        return _tiers.Length;
    }

    public static bool IsProduction(string name) => Of(name) == Production;
}
