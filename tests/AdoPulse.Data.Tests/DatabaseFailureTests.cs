using Microsoft.Data.Sqlite;

namespace AdoPulse.Data.Tests;

/// <summary>
/// F-095: a database failure is described by its likely cause, in words someone at the server can act on, with no
/// path, connection string, or provider message. Anything unknown gets no description, so callers keep their
/// general message.
/// </summary>
public sealed class DatabaseFailureTests
{
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;
    private const int SqliteReadOnly = 8;
    private const int SqliteFull = 13;
    private const int SqliteCantOpen = 14;
    private const int SqliteCorrupt = 11;

    [Theory]
    [InlineData(SqliteBusy)]
    [InlineData(SqliteLocked)]
    public void A_busy_or_locked_database_means_another_process_has_it_open(int code)
    {
        var description = DatabaseFailure.Describe(new SqliteException("database is locked /secret/data/adopulse.db", code));

        Assert.Equal(DatabaseFailure.InUse, description);
        Assert.Contains("app pool", description, StringComparison.Ordinal);
    }

    [Fact]
    public void A_read_only_database_names_the_data_folder_rights()
    {
        Assert.Equal(DatabaseFailure.ReadOnly, DatabaseFailure.Describe(new SqliteException("attempt to write a readonly database", SqliteReadOnly)));
    }

    [Fact]
    public void A_database_that_cannot_be_opened_names_the_missing_or_unreachable_folder()
    {
        Assert.Equal(DatabaseFailure.CannotOpen, DatabaseFailure.Describe(new SqliteException("unable to open database file", SqliteCantOpen)));
    }

    [Theory]
    [MemberData(nameof(FolderErrors))]
    public void A_folder_that_is_missing_or_refused_names_the_data_folder(Exception error) =>
        Assert.Equal(DatabaseFailure.CannotOpen, DatabaseFailure.Describe(error));

    public static TheoryData<Exception> FolderErrors() =>
    [
        new UnauthorizedAccessException("Access to the path '/secret/data' is denied."),
        new DirectoryNotFoundException("Could not find a part of the path '/secret/data'."),
    ];

    [Fact]
    public void A_full_disk_says_so()
    {
        Assert.Equal(DatabaseFailure.DiskFull, DatabaseFailure.Describe(new SqliteException("database or disk is full", SqliteFull)));
    }

    [Fact]
    public void The_cause_is_found_inside_a_wrapping_exception()
    {
        var wrapped = new InvalidOperationException("An error occurred while applying migrations.",
            new SqliteException("database is locked", SqliteBusy));

        Assert.Equal(DatabaseFailure.InUse, DatabaseFailure.Describe(wrapped));
    }

    [Theory]
    [MemberData(nameof(UnknownErrors))]
    public void Anything_else_gets_no_description(Exception error) => Assert.Null(DatabaseFailure.Describe(error));

    public static TheoryData<Exception> UnknownErrors() =>
    [
        new SqliteException("database disk image is malformed", SqliteCorrupt),
        new InvalidOperationException("something else"),
    ];

    [Fact]
    public void No_description_carries_a_path_or_a_provider_message()
    {
        Assert.All([DatabaseFailure.InUse, DatabaseFailure.ReadOnly, DatabaseFailure.CannotOpen, DatabaseFailure.DiskFull], description =>
        {
            Assert.DoesNotContain("/", description, StringComparison.Ordinal);
            Assert.DoesNotContain("\\", description, StringComparison.Ordinal);
            Assert.DoesNotContain("adopulse.db", description, StringComparison.Ordinal);
        });
    }
}
