using AdoPulse.Api.Database;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Tests;

[Trait("Category", "Integration")]
public sealed class DatabaseStartupTests
{
    [Fact]
    public void App_refuses_to_start_with_pending_migrations_and_names_the_command()
    {
        using var database = new TestDatabaseFile();
        using var factory = new ApiFactory(database);

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("AdoPulse.Api migrate", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(database.Path, error.Message, StringComparison.Ordinal);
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
    public async Task App_starts_after_the_migrate_command()
    {
        using var database = new TestDatabaseFile();
        Assert.Equal(0, await ApiFactory.MigrateAsync(database));
        using var factory = new ApiFactory(database);

        using var client = factory.CreateClient();

        Assert.Contains("AgentSnapshots", database.Tables());
    }

    [Fact]
    public void Unknown_provider_stops_startup_with_a_specific_error()
    {
        using var database = new TestDatabaseFile();
        using var factory = new ApiFactory(database, new Dictionary<string, string?> { ["Database:Provider"] = "Oracle" });

        var error = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Contains("Database:Provider must be Sqlite", error.Message, StringComparison.Ordinal);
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
