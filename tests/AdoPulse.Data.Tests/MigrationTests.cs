using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AdoPulse.Data.Tests;

public sealed class MigrationTests
{
    [Fact]
    public async Task Sqlite_migrations_match_the_model()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();

        Assert.False(context.Database.HasPendingModelChanges(), "Add a SQLite migration for the model change.");
        Assert.NotEmpty(context.Database.GetMigrations());
    }

    [Fact]
    public void Sqlite_migrations_store_times_as_utc_ticks()
    {
        using var sqlite = new SqliteAdoPulseDbContext(new DbContextOptionsBuilder<SqliteAdoPulseDbContext>().UseSqlite("Data Source=:memory:").Options);

        var script = sqlite.GetService<IMigrator>().GenerateScript();

        // SQLite cannot compare DateTimeOffset in queries, so times are stored as UTC ticks (INTEGER).
        Assert.Matches(@"""CapturedAt""\s+INTEGER", script);
        Assert.Matches(@"""StartedAt""\s+INTEGER", script);
    }

    [Fact]
    public async Task Migrating_creates_both_tables_and_is_safe_to_repeat()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();

        await context.Database.MigrateAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, await context.AgentSnapshots.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, await context.CollectorRuns.CountAsync(TestContext.Current.CancellationToken));
        Assert.Empty(await context.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken));
    }
}
