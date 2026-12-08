using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Data.Tests;

/// <summary>
/// F-095: the lock EF Core leaves in <c>__EFMigrationsLock</c> when a migrate run is stopped part-way. Finding it
/// lets migrate explain instead of waiting forever; releasing it removes only that row.
/// </summary>
public sealed class MigrationLockTests
{
    [Fact]
    public async Task Finds_nothing_after_a_normal_migrate()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();

        Assert.Null(await MigrationLock.FindAsync(context.Database, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Finds_nothing_in_a_database_that_was_never_migrated()
    {
        await using var database = await SqliteTestDatabase.CreateEmptyAsync();
        await using var context = database.NewContext();

        Assert.Null(await MigrationLock.FindAsync(context.Database, TestContext.Current.CancellationToken));
        Assert.Null(await MigrationLock.ReleaseAsync(context.Database, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Never_creates_a_database_file_that_does_not_exist()
    {
        var path = Path.Combine(Path.GetTempPath(), "adopulse-tests", Guid.NewGuid().ToString("N"), "adopulse.db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var context = new SqliteAdoPulseDbContext(new DbContextOptionsBuilder<SqliteAdoPulseDbContext>()
            .UseSqlite($"Data Source={path}").Options);

        Assert.Null(await MigrationLock.FindAsync(context.Database, TestContext.Current.CancellationToken));
        Assert.Null(await MigrationLock.ReleaseAsync(context.Database, TestContext.Current.CancellationToken));

        Assert.False(File.Exists(path));
        Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
    }

    [Theory]
    [InlineData("2026-12-07 10:00:00", 2026, 12, 7, 10, 0)]
    [InlineData("2026-12-07T10:00:00.0000000+00:00", 2026, 12, 7, 10, 0)]
    public async Task Finds_a_leftover_lock_and_when_it_was_taken(string timestamp, int year, int month, int day, int hour, int minute)
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        await PlantLockAsync(context, timestamp);

        var found = await MigrationLock.FindAsync(context.Database, TestContext.Current.CancellationToken);

        Assert.NotNull(found);
        Assert.Equal(timestamp, found.Timestamp);
        Assert.Equal(new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero), found.TakenAt);
    }

    [Fact]
    public async Task Keeps_a_timestamp_it_cannot_read_as_text()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        await PlantLockAsync(context, "not a time");

        var found = await MigrationLock.FindAsync(context.Database, TestContext.Current.CancellationToken);

        Assert.NotNull(found);
        Assert.Equal("not a time", found.Timestamp);
        Assert.Null(found.TakenAt);
    }

    [Fact]
    public async Task Releasing_removes_only_the_lock_and_migrate_runs_again()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var seed = database.NewContext())
        {
            seed.CollectorRuns.Add(Snapshots.Run(new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero), null));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
            await PlantLockAsync(seed, "2026-12-07 10:00:00");
        }
        await using var context = database.NewContext();
        var history = await HistoryAsync(context);

        var released = await MigrationLock.ReleaseAsync(context.Database, TestContext.Current.CancellationToken);

        Assert.NotNull(released);
        Assert.Equal("2026-12-07 10:00:00", released.Timestamp);
        Assert.Null(await MigrationLock.FindAsync(context.Database, TestContext.Current.CancellationToken));
        Assert.Equal(history, await HistoryAsync(context));
        Assert.Equal(1, await context.CollectorRuns.CountAsync(TestContext.Current.CancellationToken));
        Assert.Contains(MigrationLock.TableName, await TablesAsync(context));
        await context.Database.MigrateAsync(TestContext.Current.CancellationToken);
    }

    internal static async Task PlantLockAsync(DbContext context, string timestamp) =>
        await context.Database.ExecuteSqlAsync(
            $"INSERT INTO \"__EFMigrationsLock\" (\"Id\", \"Timestamp\") VALUES (1, {timestamp})", TestContext.Current.CancellationToken);

    private static async Task<List<string>> HistoryAsync(DbContext context) =>
        await context.Database.SqlQueryRaw<string>("SELECT \"MigrationId\" AS \"Value\" FROM \"__EFMigrationsHistory\" ORDER BY 1")
            .ToListAsync(TestContext.Current.CancellationToken);

    private static async Task<List<string>> TablesAsync(DbContext context) =>
        await context.Database.SqlQueryRaw<string>("SELECT name AS \"Value\" FROM sqlite_master WHERE type = 'table'")
            .ToListAsync(TestContext.Current.CancellationToken);
}
