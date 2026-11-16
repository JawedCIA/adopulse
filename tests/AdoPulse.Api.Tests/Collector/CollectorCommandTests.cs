using AdoPulse.Api.CollectorHosting;
using Microsoft.Data.Sqlite;

namespace AdoPulse.Api.Tests.Collector;

/// <summary>Criterion 6: <c>AdoPulse.Api collector</c>, the standalone worker.</summary>
[Trait("Category", "Integration")]
public sealed class CollectorCommandTests : IDisposable
{
    private readonly TestDatabaseFile _database = new();
    private readonly StringWriter _output = new();
    private readonly StringWriter _errors = new();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _database.Dispose();
        _output.Dispose();
        _errors.Dispose();
    }

    private Task<int> RunAsync(CancellationToken cancellationToken, params string[] args) =>
        CollectorCommand.RunAsync(
        [
            "--Database:Provider=Sqlite",
            $"--ConnectionStrings:AdoPulse={_database.ConnectionString}",
            $"--DataProtection:KeysPath={Path.Combine(_database.Folder, "keys")}",
            $"--DataProtection:CertificatePath={TestCertificate.PfxPath}",
            .. args,
        ],
        _output, _errors, cancellationToken);

    [Theory]
    [InlineData(null)]
    [InlineData("InProcess")]
    [InlineData("Disabled")]
    public async Task It_refuses_to_start_unless_the_mode_is_standalone(string? mode)
    {
        var exit = await RunAsync(TestContext.Current.CancellationToken, mode is null ? [] : [$"--Collector:Mode={mode}"]);

        Assert.Equal(1, exit);
        Assert.Contains("Collector:Mode must be Standalone", _errors.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_points_to_the_migrate_command_when_the_database_is_not_migrated()
    {
        var exit = await RunAsync(TestContext.Current.CancellationToken, "--Collector:Mode=Standalone");

        Assert.Equal(1, exit);
        Assert.Contains("migrate", _errors.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_standalone_mode_it_runs_until_stopped()
    {
        Assert.Equal(0, await ApiFactory.MigrateAsync(_database));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        stop.CancelAfter(TimeSpan.FromSeconds(3));

        var exit = await RunAsync(stop.Token, "--Collector:Mode=Standalone");

        Assert.Equal(0, exit);
        Assert.Contains("Collector running", _output.ToString(), StringComparison.Ordinal);
        Assert.Equal(string.Empty, _errors.ToString());
    }
}
