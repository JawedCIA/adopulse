using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AdoPulse.Data.Tests;

/// <summary>A private in-memory SQLite database, kept alive for the test by an open connection.</summary>
public sealed class SqliteTestDatabase : IAsyncDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    private SqliteTestDatabase()
    {
    }

    public static async Task<SqliteTestDatabase> CreateMigratedAsync()
    {
        var database = new SqliteTestDatabase();
        await database._connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var context = database.NewContext();
        await context.Database.MigrateAsync(TestContext.Current.CancellationToken);
        return database;
    }

    public SqliteAdoPulseDbContext NewContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<SqliteAdoPulseDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(interceptors)
            .Options);

    public async ValueTask DisposeAsync() => await _connection.DisposeAsync();
}
