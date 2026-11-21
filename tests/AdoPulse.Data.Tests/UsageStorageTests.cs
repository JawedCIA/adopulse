using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Data.Tests;

/// <summary>F-050: who was active, per hour and kind of activity; the usage scans; and activity retention.</summary>
public sealed class UsageStorageTests
{
    private static readonly Guid _profile = Guid.Parse("4f7d2c1a-0000-0000-0000-000000000050");
    private static readonly DateTimeOffset _now = new(2026, 11, 21, 9, 0, 0, TimeSpan.Zero);

    private static UserActivity Activity(DateTimeOffset hour, string person = "d291b0c4", string kind = UserActivity.WorkItem) => new()
    {
        ProfileId = _profile,
        Collection = "DefaultCollection",
        Project = "Platform",
        Hour = hour,
        Kind = kind,
        PersonId = person,
        DisplayName = "Jamal Hartnett",
        Account = @"FABRIKAM\jamal",
        Count = 3,
    };

    [Fact]
    public async Task Activity_and_scans_round_trip()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            write.UserActivities.Add(Activity(_now));
            write.UsageScans.Add(new UsageScan
            {
                ProfileId = _profile,
                Collection = "DefaultCollection",
                Project = "Platform",
                Kind = UserActivity.Push,
                Since = _now.AddDays(-30),
                ReadAt = _now,
            });
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var activity = await read.UserActivities.SingleAsync(TestContext.Current.CancellationToken);
        var scan = await read.UsageScans.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal((_now, "workItem", "d291b0c4", "Jamal Hartnett", @"FABRIKAM\jamal", 3),
            (activity.Hour, activity.Kind, activity.PersonId, activity.DisplayName, activity.Account, activity.Count));
        Assert.Equal(("push", _now.AddDays(-30), (DateTimeOffset?)_now), (scan.Kind, scan.Since, scan.ReadAt));
        Assert.Equal(["workItem", "build", "pullRequest", "push"], UserActivity.Kinds);
    }

    [Fact]
    public async Task A_person_has_one_row_per_hour_kind_and_project()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        context.UserActivities.AddRange(Activity(_now), Activity(_now));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));

        await using var other = database.NewContext();
        other.UserActivities.AddRange(Activity(_now), Activity(_now, kind: UserActivity.Build), Activity(_now, person: "other"), Activity(_now.AddHours(1)));
        await other.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Retention_removes_activity_older_than_its_window_which_defaults_to_30_days()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var seed = database.NewContext())
        {
            seed.UserActivities.AddRange(Activity(_now.AddDays(-10)), Activity(_now.AddDays(-2)));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using var context = database.NewContext();
        var service = new RetentionService(context, new FakeClock(_now), Options.Create(new DatabaseOptions
        {
            Provider = "Sqlite",
            ConnectionString = "Data Source=:memory:",
            Retention = { ActivityDays = 7 },
        }));

        var result = await service.PurgeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(30, new RetentionOptions().ActivityDays);
        Assert.Equal(1, result.ActivitiesDeleted);
        Assert.Equal(_now.AddDays(-2), (await context.UserActivities.SingleAsync(TestContext.Current.CancellationToken)).Hour);
        var options = new DatabaseOptions { Provider = "Sqlite", ConnectionString = "Data Source=:memory:" };
        options.Retention.ActivityDays = 0;
        Assert.Contains(options.Validate(), error => error.Contains("Database:Retention:ActivityDays", StringComparison.Ordinal));
    }
}
