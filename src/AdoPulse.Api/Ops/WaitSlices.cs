namespace AdoPulse.Api.Ops;

/// <summary>
/// Wait times grouped into time slices with p50 and p95 per slice (F-031). Slices are aligned to the
/// UTC clock (a 5-minute slice starts at :00, :05, ...; a 6-hour slice at 00:00, 06:00, ...), and the
/// window ends with the slice that holds now, so its bounds only move when a new slice starts.
/// </summary>
public static class WaitSlices
{
    /// <summary>A range: how long each slice is and how many slices it shows.</summary>
    public sealed record RangeSpec(string Name, TimeSpan Slice, int Count);

    /// <summary>From is inclusive, To exclusive.</summary>
    public sealed record SliceWindow(DateTimeOffset From, DateTimeOffset To);

    public const string DefaultRange = "24h";

    private static readonly RangeSpec[] _ranges =
    [
        new("1h", TimeSpan.FromMinutes(5), 12),
        new("6h", TimeSpan.FromMinutes(15), 24),
        new("24h", TimeSpan.FromHours(1), 24),
        new("7d", TimeSpan.FromHours(6), 28),
    ];

    public static IReadOnlyList<string> RangeNames { get; } = [.. _ranges.Select(range => range.Name)];

    public static bool TryGetRange(string? name, out RangeSpec range)
    {
        range = _ranges.FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal))!;
        return range is not null;
    }

    public static SliceWindow Window(RangeSpec range, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(range);
        var ticks = now.UtcTicks;
        var sliceTicks = range.Slice.Ticks;
        var to = new DateTimeOffset(ticks - (ticks % sliceTicks) + sliceTicks, TimeSpan.Zero);
        return new SliceWindow(to - (range.Slice * range.Count), to);
    }

    /// <summary>One entry per slice, oldest first; waits outside the window are ignored.</summary>
    public static IReadOnlyList<WaitSlice> Build(RangeSpec range, SliceWindow window, IEnumerable<(DateTimeOffset AssignedAt, double WaitSeconds)> waits)
    {
        ArgumentNullException.ThrowIfNull(range);
        ArgumentNullException.ThrowIfNull(window);
        var buckets = new List<double>[range.Count];
        for (var i = 0; i < buckets.Length; i++)
        {
            buckets[i] = [];
        }
        foreach (var (assignedAt, waitSeconds) in waits)
        {
            if (assignedAt < window.From || assignedAt >= window.To)
            {
                continue;
            }
            buckets[(int)((assignedAt - window.From).Ticks / range.Slice.Ticks)].Add(waitSeconds);
        }
        return [.. buckets.Select((bucket, i) => new WaitSlice(
            window.From + (range.Slice * i),
            bucket.Count,
            bucket.Count == 0 ? null : Percentile(bucket, 50),
            bucket.Count == 0 ? null : Percentile(bucket, 95)))];
    }

    /// <summary>Nearest-rank percentile: the smallest value with at least p percent of the values at or below it.</summary>
    public static double Percentile(IReadOnlyCollection<double> values, int percent)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentOutOfRangeException.ThrowIfZero(values.Count);
        var sorted = values.Order().ToArray();
        var rank = (int)Math.Ceiling(percent / 100d * sorted.Length);
        return sorted[Math.Clamp(rank, 1, sorted.Length) - 1];
    }
}
