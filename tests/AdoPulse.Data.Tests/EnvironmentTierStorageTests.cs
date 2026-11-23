using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Data.Tests;

/// <summary>F-068: the environment names an Admin moved from their default tier, and the version of each connection's set.</summary>
public sealed class EnvironmentTierStorageTests
{
    private static readonly Guid _profile = Guid.Parse("4f7d2c1a-0000-0000-0000-000000000068");
    private static readonly DateTimeOffset _now = new(2026, 11, 23, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Tier_changes_and_the_set_version_round_trip()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        var version = Guid.NewGuid();
        await using (var write = database.NewContext())
        {
            write.EnvironmentTierOverrides.Add(new EnvironmentTierOverride { ProfileId = _profile, NameKey = "SANDBOX", Name = "Sandbox", Tier = "Development" });
            write.EnvironmentTierSets.Add(new EnvironmentTierSet { ProfileId = _profile, Version = version, UpdatedAt = _now, UpdatedBy = "alice" });
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var change = await read.EnvironmentTierOverrides.SingleAsync(TestContext.Current.CancellationToken);
        var set = await read.EnvironmentTierSets.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(("SANDBOX", "Sandbox", "Development"), (change.NameKey, change.Name, change.Tier));
        Assert.Equal((version, _now, "alice"), (set.Version, set.UpdatedAt, set.UpdatedBy));
    }

    [Fact]
    public async Task A_name_has_one_tier_per_connection()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        EnvironmentTierOverride Change(Guid profile) => new() { ProfileId = profile, NameKey = "SANDBOX", Name = "Sandbox", Tier = "Test" };
        context.EnvironmentTierOverrides.AddRange(Change(_profile), Change(_profile));
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));

        await using var other = database.NewContext();
        other.EnvironmentTierOverrides.AddRange(Change(_profile), Change(Guid.NewGuid()));
        await other.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
