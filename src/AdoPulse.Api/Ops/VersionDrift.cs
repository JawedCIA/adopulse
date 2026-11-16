using System.Globalization;

namespace AdoPulse.Api.Ops;

/// <summary>
/// Agent version drift (F-030). A pool's baseline is its most common agent version; on a tie, the
/// highest. Versions compare number by number (3.10.0 is newer than 3.9.0). A version without
/// three numeric parts cannot be compared and is never reported as drift.
/// </summary>
public static class VersionDrift
{
    public const string Older = "older";
    public const string Newer = "newer";

    public static string? Baseline(IEnumerable<string> versions)
    {
        ArgumentNullException.ThrowIfNull(versions);
        return versions
            .Where(version => Parse(version) is not null)
            .GroupBy(version => version, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count())
            .ThenByDescending(group => Parse(group.Key)!, PartsComparer.Instance)
            .Select(group => group.Key)
            .FirstOrDefault();
    }

    /// <summary><see cref="Older"/> or <see cref="Newer"/> than the baseline, or null when level or not comparable.</summary>
    public static string? Compare(string version, string? baseline)
    {
        if (Parse(version) is not { } parts || baseline is null || Parse(baseline) is not { } baseParts)
        {
            return null;
        }
        return PartsComparer.Instance.Compare(parts, baseParts) switch
        {
            < 0 => Older,
            > 0 => Newer,
            _ => null,
        };
    }

    /// <summary>"3.230.0" as [3, 230, 0]; null unless it is three or more dot-separated whole numbers.</summary>
    private static int[]? Parse(string? version)
    {
        var pieces = version?.Split('.');
        if (pieces is null || pieces.Length < 3)
        {
            return null;
        }
        var parts = new int[pieces.Length];
        for (var index = 0; index < pieces.Length; index++)
        {
            if (!int.TryParse(pieces[index], NumberStyles.None, CultureInfo.InvariantCulture, out parts[index]))
            {
                return null;
            }
        }
        return parts;
    }

    private sealed class PartsComparer : IComparer<int[]>
    {
        public static PartsComparer Instance { get; } = new();

        public int Compare(int[]? left, int[]? right)
        {
            ArgumentNullException.ThrowIfNull(left);
            ArgumentNullException.ThrowIfNull(right);
            for (var index = 0; index < Math.Max(left.Length, right.Length); index++)
            {
                var difference = (index < left.Length ? left[index] : 0).CompareTo(index < right.Length ? right[index] : 0);
                if (difference != 0)
                {
                    return difference;
                }
            }
            return 0;
        }
    }
}
