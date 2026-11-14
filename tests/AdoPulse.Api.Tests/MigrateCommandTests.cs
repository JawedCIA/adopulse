using AdoPulse.Api.Database;

namespace AdoPulse.Api.Tests;

[Trait("Category", "Integration")]
public sealed class MigrateCommandTests
{
    [Fact]
    public async Task Applies_migrations_and_is_safe_to_run_twice()
    {
        using var database = new TestDatabaseFile();

        var first = await ApiFactory.MigrateAsync(database);
        var second = await ApiFactory.MigrateAsync(database);

        Assert.Equal(0, first);
        Assert.Equal(0, second);
        Assert.Contains("AgentSnapshots", database.Tables());
        Assert.Contains("__EFMigrationsHistory", database.Tables());
    }

    [Fact]
    public async Task Uses_the_migrations_connection_string_when_set()
    {
        using var app = new TestDatabaseFile();
        using var migrations = new TestDatabaseFile();

        var exitCode = await ApiFactory.MigrateAsync(app, $"--ConnectionStrings:AdoPulseMigrations={migrations.ConnectionString}");

        Assert.Equal(0, exitCode);
        Assert.Contains("AgentSnapshots", migrations.Tables());
        Assert.Empty(app.Tables());
    }

    [Fact]
    public async Task Fails_with_exit_code_1_and_a_clear_message_on_bad_configuration()
    {
        var errors = new StringWriter();

        var exitCode = await MigrateCommand.RunAsync(
            ["--Database:Provider=", "--ConnectionStrings:AdoPulse=Data Source=secret-path.db"], TextWriter.Null, errors, TestContext.Current.CancellationToken);

        Assert.Equal(1, exitCode);
        Assert.Contains("Database:Provider is required", errors.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("secret-path", errors.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reports_what_it_applied()
    {
        using var database = new TestDatabaseFile();
        var output = new StringWriter();

        await AdoPulse.Api.Database.MigrateCommand.RunAsync(
            ["--Database:Provider=Sqlite", $"--ConnectionStrings:AdoPulse={database.ConnectionString}"],
            output, TextWriter.Null, TestContext.Current.CancellationToken);

        Assert.Contains("Applied", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(database.Path, output.ToString(), StringComparison.Ordinal);
    }
}
