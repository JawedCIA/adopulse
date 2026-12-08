using System.Runtime.Versioning;
using AdoPulse.Api.Database;
using AdoPulse.Data;
using Microsoft.Data.Sqlite;

namespace AdoPulse.Api.Tests;

/// <summary>
/// F-095: migrate says what it is doing, is never silent through a long step, stops and explains at a leftover lock
/// instead of waiting forever, releases that lock on request, and names the likely cause of a failure.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MigrateProgressTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 7, 18, 0, 0, TimeSpan.Zero);

    private static async Task<(int Code, string Output, string Errors)> MigrateAsync(
        TestDatabaseFile database, TimeProvider? time = null, params string[] extraArgs)
    {
        var output = new StringWriter();
        var errors = new StringWriter();
        var code = await MigrateCommand.RunAsync(
            ["--Database:Provider=Sqlite", $"--ConnectionStrings:AdoPulse={database.ConnectionString}", .. extraArgs],
            output, errors, TestContext.Current.CancellationToken, time ?? new ManualTimeProvider(_now));
        return (code, output.ToString(), errors.ToString());
    }

    private static async Task PlantLockAsync(TestDatabaseFile database, string timestamp)
    {
        await using var connection = new SqliteConnection(database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO \"__EFMigrationsLock\" (\"Id\", \"Timestamp\") VALUES (1, $timestamp)";
        command.Parameters.AddWithValue("$timestamp", timestamp);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Lists_what_it_will_apply_then_each_step_then_the_summary()
    {
        using var database = new TestDatabaseFile();

        var (code, output, _) = await MigrateAsync(database);

        Assert.Equal(0, code);
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Matches(@"^\d+ to apply: InitialCreate, ", lines[0]);
        Assert.StartsWith("Applying 1 of ", lines[1], StringComparison.Ordinal);
        Assert.EndsWith(": InitialCreate…", lines[1], StringComparison.Ordinal);
        Assert.StartsWith("done in ", lines[2], StringComparison.Ordinal);
        Assert.Contains(lines, line => line.StartsWith("Applying ", StringComparison.Ordinal) && line.EndsWith(": AgentHours…", StringComparison.Ordinal));
        Assert.StartsWith("Applied ", lines[^1], StringComparison.Ordinal);
        Assert.DoesNotContain(database.Path, output, StringComparison.Ordinal);
        Assert.DoesNotContain("20261", output, StringComparison.Ordinal); // names, not migration ids
    }

    private static async Task<string> JournalModeAsync(TestDatabaseFile database)
    {
        await using var connection = new SqliteConnection(database.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode";
        return (string)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    // EF Core turns on write-ahead logging only when it creates the database file itself; the lock check must not
    // create the file first, or the collector's writes and the app's reads block each other.
    [Fact]
    public async Task A_fresh_database_is_created_in_wal_mode()
    {
        using var database = new TestDatabaseFile();

        Assert.Equal(0, (await MigrateAsync(database)).Code);

        Assert.Equal("wal", await JournalModeAsync(database));
    }

    [Fact]
    public async Task Release_lock_does_not_create_a_missing_database()
    {
        using var database = new TestDatabaseFile();

        var (code, output, _) = await MigrateAsync(database, null, "--release-lock");

        Assert.Equal(0, code);
        Assert.Contains(MigrationMessages.NoLock, output, StringComparison.Ordinal);
        Assert.False(File.Exists(database.Path));
    }

    [Fact]
    public async Task Says_the_database_is_up_to_date_when_nothing_is_pending()
    {
        using var database = new TestDatabaseFile();
        await MigrateAsync(database);

        var (code, output, _) = await MigrateAsync(database);

        Assert.Equal(0, code);
        Assert.Contains("The database is up to date", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_leftover_lock_stops_with_code_2_and_explains_without_changing_anything()
    {
        using var database = new TestDatabaseFile();
        await MigrateAsync(database);
        await PlantLockAsync(database, "2026-12-07 10:00:00");
        var tables = database.Tables();

        var (code, output, errors) = await MigrateAsync(database);

        Assert.Equal(2, code);
        Assert.Contains("stopped part-way", errors, StringComparison.Ordinal);
        Assert.Contains("2026-12-07 10:00:00 UTC", errors, StringComparison.Ordinal);
        Assert.Contains("migrate --release-lock", errors, StringComparison.Ordinal);
        Assert.DoesNotContain("may be running right now", errors, StringComparison.Ordinal);
        Assert.DoesNotContain(database.Path, errors, StringComparison.Ordinal);
        Assert.Empty(output);
        Assert.Equal(tables, database.Tables());
    }

    [Fact]
    public async Task A_lock_under_a_minute_old_warns_that_another_migrate_may_be_running()
    {
        using var database = new TestDatabaseFile();
        await MigrateAsync(database);
        await PlantLockAsync(database, _now.AddSeconds(-20).ToString("O", System.Globalization.CultureInfo.InvariantCulture));

        var (code, _, errors) = await MigrateAsync(database);

        Assert.Equal(2, code);
        Assert.Contains("may be running right now", errors, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Release_lock_removes_it_and_the_next_migrate_succeeds()
    {
        using var database = new TestDatabaseFile();
        await MigrateAsync(database);
        await PlantLockAsync(database, "2026-12-07 10:00:00");

        var (code, output, _) = await MigrateAsync(database, null, "--release-lock");

        Assert.Equal(0, code);
        Assert.Contains("Released the migration lock taken at 2026-12-07 10:00:00 UTC", output, StringComparison.Ordinal);
        Assert.Contains("Run `AdoPulse.Api migrate` again", output, StringComparison.Ordinal);
        Assert.Equal(0, (await MigrateAsync(database)).Code);
    }

    [Fact]
    public async Task Release_lock_says_when_there_is_none()
    {
        using var database = new TestDatabaseFile();
        await MigrateAsync(database);

        var (code, output, _) = await MigrateAsync(database, null, "--release-lock");

        Assert.Equal(0, code);
        Assert.Contains("There is no migration lock to release", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_database_held_by_another_process_names_the_cause()
    {
        // An empty database in WAL mode, as AdoPulse creates it, with every migration still to apply: readers are not
        // blocked in WAL mode, so the other process has to hold the write lock that migrate needs.
        using var database = new TestDatabaseFile();
        await using var holder = new SqliteConnection(database.ConnectionString);
        await holder.OpenAsync(TestContext.Current.CancellationToken);
        await using (var exclusive = holder.CreateCommand())
        {
            exclusive.CommandText = "PRAGMA journal_mode = wal; BEGIN EXCLUSIVE";
            await exclusive.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var output = new StringWriter();
        var errors = new StringWriter();
        var code = await MigrateCommand.RunAsync(
            ["--Database:Provider=Sqlite", $"--ConnectionStrings:AdoPulse={database.ConnectionString};Default Timeout=1"],
            output, errors, TestContext.Current.CancellationToken, new ManualTimeProvider(_now));

        Assert.Equal(1, code);
        Assert.Contains(DatabaseFailure.InUse, errors.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(database.Path, errors.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task A_read_only_database_names_the_cause()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || Environment.UserName == "root", "File modes do not stop this account from writing");
        using var database = new TestDatabaseFile();
        await File.WriteAllBytesAsync(database.Path, [], TestContext.Current.CancellationToken);
        File.SetUnixFileMode(database.Path, UnixFileMode.UserRead | UnixFileMode.GroupRead);

        var (code, _, errors) = await MigrateAsync(database);

        Assert.Equal(1, code);
        Assert.Contains(DatabaseFailure.ReadOnly, errors, StringComparison.Ordinal);
        Assert.DoesNotContain(database.Path, errors, StringComparison.Ordinal);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task A_missing_folder_it_cannot_create_names_the_cause()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || Environment.UserName == "root", "File modes do not stop this account from writing");
        using var database = new TestDatabaseFile();
        File.SetUnixFileMode(database.Folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var output = new StringWriter();
            var errors = new StringWriter();
            var code = await MigrateCommand.RunAsync(
                ["--Database:Provider=Sqlite", $"--ConnectionStrings:AdoPulse=Data Source={Path.Combine(database.Folder, "data", "adopulse.db")}"],
                output, errors, TestContext.Current.CancellationToken, new ManualTimeProvider(_now));

            Assert.Equal(1, code);
            Assert.Contains(DatabaseFailure.CannotOpen, errors.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain(database.Folder, errors.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            File.SetUnixFileMode(database.Folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void The_heartbeat_says_a_step_is_still_running_every_30_seconds_until_it_ends()
    {
        var time = new ManualTimeProvider(_now);
        var output = new StringWriter();

        using (new StepHeartbeat(time, output, "AgentHours"))
        {
            Assert.Equal(StepHeartbeat.Interval, TimeSpan.FromSeconds(30));
            time.Advance(TimeSpan.FromSeconds(30));
            time.FireTimers();
            time.Advance(TimeSpan.FromSeconds(90));
            time.FireTimers();
        }
        time.Advance(TimeSpan.FromSeconds(30));
        time.FireTimers();

        var lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(
            [
                "Still applying AgentHours, 30 s so far. Large databases take longer; do not stop it.",
                "Still applying AgentHours, 2 min so far. Large databases take longer; do not stop it.",
            ],
            lines);
        Assert.Equal(0, time.ActiveTimers);
    }

    [Theory]
    [InlineData(0.4, "under 1 s")]
    [InlineData(1, "1 s")]
    [InlineData(59.9, "59 s")]
    [InlineData(60, "1 min")]
    [InlineData(192, "3 min 12 s")]
    [InlineData(3600, "1 h")]
    [InlineData(3_900, "1 h 5 min")]
    public void Durations_read_in_whole_units(double seconds, string expected) =>
        Assert.Equal(expected, MigrationMessages.Duration(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Migration_ids_show_as_their_names() =>
        Assert.Equal("AgentHours", MigrationMessages.NameOf("20261203173447_AgentHours"));
}
