using AdoPulse.Api.Database;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Tests;

[Trait("Category", "Integration")]
public sealed class DatabaseStartupTests
{
    [Fact]
    public async Task App_refuses_to_start_with_pending_migrations_and_names_the_command()
    {
        var error = await StartupProbe.StartAsync(new Dictionary<string, string?> { ["Database:MigrateOnStartup"] = "false" });

        var pending = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("AdoPulse.Api migrate", pending.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("adopulse.db", pending.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void App_migrates_at_startup_only_when_enabled()
    {
        using var database = new TestDatabaseFile();
        using var factory = new ApiFactory(database, new Dictionary<string, string?> { ["Database:MigrateOnStartup"] = "true" });

        using var client = factory.CreateClient();

        Assert.Contains("AgentSnapshots", database.Tables());
        Assert.Contains("CollectorRuns", database.Tables());
    }

    [Fact]
    public async Task Migrating_at_startup_creates_a_fresh_database_in_wal_mode()
    {
        using var database = new TestDatabaseFile();
        using var factory = new ApiFactory(database, new Dictionary<string, string?> { ["Database:MigrateOnStartup"] = "true" });

        using var client = factory.CreateClient();

        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode";
        Assert.Equal("wal", await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task App_starts_after_the_migrate_command()
    {
        using var database = new TestDatabaseFile();
        Assert.Equal(0, await ApiFactory.MigrateAsync(database));
        using var factory = new ApiFactory(database);

        using var client = factory.CreateClient();

        Assert.Contains("AgentSnapshots", database.Tables());
    }

    [Fact]
    public async Task Migrating_at_startup_stops_and_explains_a_leftover_lock_instead_of_waiting()
    {
        using var database = new TestDatabaseFile();
        Assert.Equal(0, await ApiFactory.MigrateAsync(database));
        await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(database.ConnectionString))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO \"__EFMigrationsLock\" (\"Id\", \"Timestamp\") VALUES (1, '2026-12-07 10:00:00')";
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var error = await StartupProbe.StartAsync(database, new Dictionary<string, string?> { ["Database:MigrateOnStartup"] = "true" });

        var locked = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("stopped part-way", locked.Message, StringComparison.Ordinal);
        Assert.Contains("migrate --release-lock", locked.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("adopulse.db", locked.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_provider_stops_startup_with_a_specific_error()
    {
        var error = await StartupProbe.StartAsync(new Dictionary<string, string?> { ["Database:Provider"] = "Oracle" });

        var validation = Assert.IsType<OptionsValidationException>(error);
        Assert.Contains("Database:Provider must be Sqlite", validation.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Runs_daily_retention_in_the_background()
    {
        using var database = new TestDatabaseFile();
        using var factory = new ApiFactory(database, new Dictionary<string, string?> { ["Database:MigrateOnStartup"] = "true" });

        Assert.Contains(factory.Services.GetServices<IHostedService>(), service => service is RetentionBackgroundService);
        Assert.Equal(TimeSpan.FromDays(1), RetentionBackgroundService.Interval);
    }
}
