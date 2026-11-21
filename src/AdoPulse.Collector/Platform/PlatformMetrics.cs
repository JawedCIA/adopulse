using System.Text.Json;
using AdoPulse.AzureDevOps;
using AdoPulse.Data;

namespace AdoPulse.Collector.Platform;

/// <summary>
/// Adds up the requests each connection's clients send (F-051), in memory, per minute and API area; the platform
/// job saves the finished minutes. Holds counts and durations only: no URLs, queries, or bodies.
/// </summary>
public sealed class PlatformMetrics(TimeProvider time)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<(Guid Profile, DateTimeOffset Minute, string Area), PlatformMinute> _open = [];

    /// <summary>The name an outcome is stored and shown under: success, clientError, throttled, and so on.</summary>
    public static string Name(RequestOutcome outcome) => JsonNamingPolicy.CamelCase.ConvertName(outcome.ToString());

    /// <summary>An observer for one connection's clients.</summary>
    public IRequestObserver For(Guid profileId) => new Observer(this, profileId);

    /// <summary>Removes and returns the connection's minutes that have ended.</summary>
    public IReadOnlyList<PlatformMinute> TakeFinished(Guid profileId)
    {
        var current = MinuteOf(time.GetUtcNow());
        lock (_lock)
        {
            var finished = _open.Where(entry => entry.Key.Profile == profileId && entry.Key.Minute < current).ToList();
            foreach (var entry in finished)
            {
                _open.Remove(entry.Key);
            }
            return [.. finished.Select(entry => entry.Value)];
        }
    }

    /// <summary>Adds <paramref name="from"/>'s counts to <paramref name="into"/> (same connection, minute, and area).</summary>
    public static void Merge(PlatformMinute into, PlatformMinute from)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(from);
        into.Successes += from.Successes;
        into.ClientErrors += from.ClientErrors;
        into.Throttled += from.Throttled;
        into.ServerErrors += from.ServerErrors;
        into.Timeouts += from.Timeouts;
        into.NetworkErrors += from.NetworkErrors;
        into.CircuitOpen += from.CircuitOpen;
        into.TotalMilliseconds += from.TotalMilliseconds;
        into.MaxMilliseconds = Math.Max(into.MaxMilliseconds, from.MaxMilliseconds);
        into.Latency = [.. into.Latency.Zip(from.Latency, (left, right) => left + right)];
    }

    private static DateTimeOffset MinuteOf(DateTimeOffset at)
    {
        var utc = at.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, 0, TimeSpan.Zero);
    }

    private void Record(Guid profileId, RequestObservation observation)
    {
        var key = (profileId, MinuteOf(time.GetUtcNow()), observation.Area);
        lock (_lock)
        {
            if (!_open.TryGetValue(key, out var minute))
            {
                minute = new PlatformMinute { ProfileId = profileId, Minute = key.Item2, Area = observation.Area };
                _open[key] = minute;
            }
            switch (observation.Outcome)
            {
                case RequestOutcome.Success: minute.Successes++; break;
                case RequestOutcome.ClientError: minute.ClientErrors++; break;
                case RequestOutcome.Throttled: minute.Throttled++; break;
                case RequestOutcome.ServerError: minute.ServerErrors++; break;
                case RequestOutcome.Timeout: minute.Timeouts++; break;
                case RequestOutcome.NetworkError: minute.NetworkErrors++; break;
                case RequestOutcome.CircuitOpen: minute.CircuitOpen++; return;
            }
            var milliseconds = (long)Math.Max(0, observation.Duration.TotalMilliseconds);
            minute.TotalMilliseconds += milliseconds;
            minute.MaxMilliseconds = Math.Max(minute.MaxMilliseconds, milliseconds);
            var bucket = 0;
            while (bucket < PlatformMinute.LatencyBoundsMilliseconds.Count && milliseconds > PlatformMinute.LatencyBoundsMilliseconds[bucket])
            {
                bucket++;
            }
            minute.Latency[bucket]++;
        }
    }

    private sealed class Observer(PlatformMetrics metrics, Guid profileId) : IRequestObserver
    {
        public void Observe(RequestObservation observation) => metrics.Record(profileId, observation);
    }
}
