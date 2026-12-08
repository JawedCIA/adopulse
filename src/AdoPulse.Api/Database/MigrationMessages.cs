using System.Globalization;
using AdoPulse.Data;

namespace AdoPulse.Api.Database;

/// <summary>
/// What migrate and the startup check say about migrations (F-095), in words someone at the server can act on.
/// None of them carries a path or a connection string.
/// </summary>
public static class MigrationMessages
{
    /// <summary>A lock younger than this may belong to a migrate that is still running.</summary>
    public static readonly TimeSpan RecentLock = TimeSpan.FromMinutes(1);

    /// <summary>"InitialCreate" for "20261114221411_InitialCreate": the name without its timestamp.</summary>
    public static string NameOf(string migrationId)
    {
        ArgumentNullException.ThrowIfNull(migrationId);
        var underscore = migrationId.IndexOf('_', StringComparison.Ordinal);
        return underscore < 0 ? migrationId : migrationId[(underscore + 1)..];
    }

    /// <summary>Whole units, largest two: "under 1 s", "45 s", "3 min 12 s", "1 h 5 min".</summary>
    public static string Duration(TimeSpan duration)
    {
        if (duration < TimeSpan.FromSeconds(1))
        {
            return "under 1 s";
        }
        var hours = (int)duration.TotalHours;
        var minutes = duration.Minutes;
        var seconds = duration.Seconds;
        if (hours > 0)
        {
            return minutes > 0 ? Invariant($"{hours} h {minutes} min") : Invariant($"{hours} h");
        }
        if (minutes > 0)
        {
            return seconds > 0 ? Invariant($"{minutes} min {seconds} s") : Invariant($"{minutes} min");
        }
        return Invariant($"{seconds} s");
    }

    public static string LockHeld(MigrationLockInfo held, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(held);
        var recent = held.TakenAt is { } takenAt && now - takenAt < RecentLock && takenAt - now < RecentLock
            ? "The lock is less than a minute old, so another migrate may be running right now: wait for it to finish before releasing anything. "
            : "";
        return recent +
            $"A previous migrate was stopped part-way and left its lock in the database (taken at {TakenAt(held)}). Nothing has been changed. " +
            "If no other migrate is running and the site is offline, release the lock with `AdoPulse.Api migrate --release-lock`, " +
            "then run `AdoPulse.Api migrate` again.";
    }

    public static string Released(MigrationLockInfo released)
    {
        ArgumentNullException.ThrowIfNull(released);
        return $"Released the migration lock taken at {TakenAt(released)}. Run `AdoPulse.Api migrate` again to apply the pending migrations.";
    }

    public const string NoLock = "There is no migration lock to release.";

    private static string TakenAt(MigrationLockInfo held) =>
        held.TakenAt is { } takenAt
            ? takenAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC"
            : held.Timestamp;

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
