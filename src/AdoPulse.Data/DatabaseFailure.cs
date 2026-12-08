using Microsoft.Data.Sqlite;

namespace AdoPulse.Data;

/// <summary>
/// Plain-words causes for database failures someone at the server can fix (F-095): another process holding the
/// database, a read-only or unreachable data folder, a full disk. The descriptions carry no path, connection string,
/// or provider message; anything else returns null so the caller keeps its general message.
/// </summary>
public static class DatabaseFailure
{
    public const string InUse =
        "The database is in use by another process. Stop the AdoPulse app pool (or take the site offline with app_offline.htm), then run the command again.";

    public const string ReadOnly =
        "The database is read-only for this account. Give the account that runs AdoPulse modify rights on the data folder, then run the command again.";

    public const string CannotOpen =
        "The database could not be opened: the data folder is missing, or this account cannot reach it. Check that the folder exists and that the account has modify rights on it.";

    public const string DiskFull =
        "The disk that holds the database is full. Free at least as much space as the database takes, then run the command again.";

    // SQLite primary result codes: https://www.sqlite.org/rescode.html
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;
    private const int SqliteReadOnly = 8;
    private const int SqliteFull = 13;
    private const int SqliteCantOpen = 14;

    public static string? Describe(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            var description = current switch
            {
                SqliteException { SqliteErrorCode: SqliteBusy or SqliteLocked } => InUse,
                SqliteException { SqliteErrorCode: SqliteReadOnly } => ReadOnly,
                SqliteException { SqliteErrorCode: SqliteFull } => DiskFull,
                SqliteException { SqliteErrorCode: SqliteCantOpen } => CannotOpen,
                UnauthorizedAccessException or DirectoryNotFoundException => CannotOpen,
                _ => null,
            };
            if (description is not null)
            {
                return description;
            }
        }
        return null;
    }
}
