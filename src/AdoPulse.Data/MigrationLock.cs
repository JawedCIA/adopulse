using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace AdoPulse.Data;

/// <summary>A lock row EF Core left in <see cref="MigrationLock.TableName"/>, and when it was taken.</summary>
/// <param name="Timestamp">The stored text, as EF Core wrote it.</param>
/// <param name="TakenAt">The same moment in UTC, when the text reads as a time.</param>
public sealed record MigrationLockInfo(string Timestamp, DateTimeOffset? TakenAt);

/// <summary>
/// The SQLite migration lock (F-095). EF Core inserts a row into <c>__EFMigrationsLock</c> while it migrates and
/// deletes it at the end; a run stopped part-way leaves the row, and every later migrate waits for it forever.
/// This finds such a row before migrating, and releases it on request, touching nothing else.
/// </summary>
public static class MigrationLock
{
    public const string TableName = "__EFMigrationsLock";

    /// <summary>The lock row, or null when there is none (or no lock table, or no database, yet).</summary>
    public static async Task<MigrationLockInfo?> FindAsync(DatabaseFacade database, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        if (!await ExistsAsync(database, cancellationToken))
        {
            return null;
        }
        await database.OpenConnectionAsync(cancellationToken);
        try
        {
            return await ReadAsync(database, cancellationToken);
        }
        finally
        {
            await database.CloseConnectionAsync();
        }
    }

    /// <summary>Deletes the lock row; returns what was removed, or null when there was nothing to remove.</summary>
    public static async Task<MigrationLockInfo?> ReleaseAsync(DatabaseFacade database, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        if (!await ExistsAsync(database, cancellationToken))
        {
            return null;
        }
        await database.OpenConnectionAsync(cancellationToken);
        try
        {
            var held = await ReadAsync(database, cancellationToken);
            if (held is not null)
            {
                await using var command = database.GetDbConnection().CreateCommand();
                command.CommandText = $"DELETE FROM \"{TableName}\"";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            return held;
        }
        finally
        {
            await database.CloseConnectionAsync();
        }
    }

    // Opening a SQLite connection creates a missing database file, and EF Core switches a database to write-ahead
    // logging only when it creates the file itself. So a database that does not exist yet has no lock, and is left
    // for migrate to create.
    private static Task<bool> ExistsAsync(DatabaseFacade database, CancellationToken cancellationToken) =>
        database.GetService<IRelationalDatabaseCreator>().ExistsAsync(cancellationToken);

    private static async Task<MigrationLockInfo?> ReadAsync(DatabaseFacade database, CancellationToken cancellationToken)
    {
        var connection = database.GetDbConnection();
        await using (var exists = connection.CreateCommand())
        {
            exists.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name";
            var name = exists.CreateParameter();
            name.ParameterName = "$name";
            name.Value = TableName;
            exists.Parameters.Add(name);
            if (Convert.ToInt64(await exists.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) == 0)
            {
                return null;
            }
        }

        await using var read = connection.CreateCommand();
        read.CommandText = $"SELECT \"Timestamp\" FROM \"{TableName}\" LIMIT 1";
        await using var reader = await read.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }
        var timestamp = reader.IsDBNull(0) ? "" : reader.GetString(0);
        return new MigrationLockInfo(timestamp, ParseTime(timestamp));
    }

    private static DateTimeOffset? ParseTime(string timestamp) =>
        DateTimeOffset.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : null;
}
