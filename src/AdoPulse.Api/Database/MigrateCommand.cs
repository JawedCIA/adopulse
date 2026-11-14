using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Database;

/// <summary>
/// <c>AdoPulse.Api migrate</c>: applies pending migrations and exits (0 on success, 1 on failure).
/// Uses ConnectionStrings:AdoPulseMigrations when set, so a separate identity can own schema changes.
/// Never prints a connection string.
/// </summary>
public static class MigrateCommand
{
    public const string Name = "migrate";

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);

        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile($"appsettings.{Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production"}.json", optional: true)
            .AddEnvironmentVariables()
            .AddCommandLine(args)
            .Build();

        var options = new DatabaseOptions();
        configuration.GetSection(DatabaseOptions.SectionName).Bind(options);
        options.ConnectionString ??= configuration.GetConnectionString("AdoPulse");
        options.MigrationsConnectionString ??= configuration.GetConnectionString("AdoPulseMigrations");

        var problems = options.Validate();
        if (problems.Count > 0)
        {
            foreach (var problem in problems)
            {
                await errors.WriteLineAsync(problem);
            }
            return 1;
        }

        try
        {
            await using var db = AdoPulseDbContextFactory.Create(options, forMigrations: true);
            var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
            await db.Database.MigrateAsync(cancellationToken);
            await output.WriteLineAsync(pending.Count == 0
                ? "The database is up to date. Applied 0 migrations."
                : $"Applied {pending.Count} migration(s): {string.Join(", ", pending)}.");
            return 0;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // The type only: provider messages can include server and database names.
            await errors.WriteLineAsync($"Migration failed ({error.GetType().Name}). Check the connection settings and that the server is reachable.");
            return 1;
        }
    }
}
