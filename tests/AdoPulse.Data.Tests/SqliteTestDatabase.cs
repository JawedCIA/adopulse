using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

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

    /// <summary>An open database with no tables at all, as before the first migrate.</summary>
    public static async Task<SqliteTestDatabase> CreateEmptyAsync()
    {
        var database = new SqliteTestDatabase();
        await database._connection.OpenAsync(TestContext.Current.CancellationToken);
        return database;
    }

    /// <summary>A database migrated up to and including <paramref name="migration"/> only, to test a later migration's data steps.</summary>
    public static async Task<SqliteTestDatabase> CreateMigratedToAsync(string migration)
    {
        var database = new SqliteTestDatabase();
        await database._connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var context = database.NewContext();
        await context.GetService<IMigrator>().MigrateAsync(migration, TestContext.Current.CancellationToken);
        return database;
    }

    public SqliteAdoPulseDbContext NewContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<SqliteAdoPulseDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(interceptors)
            .Options);

    public async ValueTask DisposeAsync() => await _connection.DisposeAsync();
}
