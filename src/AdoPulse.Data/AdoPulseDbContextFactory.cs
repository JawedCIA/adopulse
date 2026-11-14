using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AdoPulse.Data;

/// <summary>Creates the provider-specific context from validated <see cref="DatabaseOptions"/>.</summary>
public static class AdoPulseDbContextFactory
{
    public static AdoPulseDbContext Create(DatabaseOptions options, bool forMigrations = false, ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        var connectionString = forMigrations && !string.IsNullOrWhiteSpace(options.MigrationsConnectionString)
            ? options.MigrationsConnectionString
            : options.ConnectionString!;

        // Sqlite is the only provider for now (ADR 0005); a new provider adds a case and its own context.
        _ = options.ParsedProvider;
        EnsureSqliteFolder(connectionString);
        return new SqliteAdoPulseDbContext(Configure(new DbContextOptionsBuilder<SqliteAdoPulseDbContext>(), loggerFactory)
            .UseSqlite(connectionString)
            .Options);
    }

    // Never enable sensitive data logging: parameter values could include ADO data.
    private static TBuilder Configure<TBuilder>(TBuilder builder, ILoggerFactory? loggerFactory)
        where TBuilder : DbContextOptionsBuilder
    {
        if (loggerFactory is not null)
        {
            builder.UseLoggerFactory(loggerFactory);
        }
        return builder;
    }

    // SQLite creates the file but not its folder.
    private static void EnsureSqliteFolder(string connectionString)
    {
        var dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
        if (string.IsNullOrEmpty(dataSource) || dataSource == ":memory:" || dataSource.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        var folder = Path.GetDirectoryName(Path.GetFullPath(dataSource));
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }
    }
}
