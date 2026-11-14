using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Database;

/// <summary>
/// Makes sure the schema is current before the app serves anything. By default it only checks and
/// refuses to start with pending migrations; with Database:MigrateOnStartup it applies them.
/// </summary>
public sealed partial class DatabaseStartupCheck(
    IServiceScopeFactory scopes, IOptions<DatabaseOptions> options, ILogger<DatabaseStartupCheck> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();

        if (options.Value.MigrateOnStartup)
        {
            await db.Database.MigrateAsync(cancellationToken);
            LogMigratedOnStartup(logger);
            return;
        }

        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).Count();
        if (pending > 0)
        {
            throw new InvalidOperationException(
                $"The database has {pending} pending migration(s). Run `AdoPulse.Api migrate` first, " +
                "or set Database:MigrateOnStartup=true to apply them at startup.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied pending database migrations at startup (Database:MigrateOnStartup).")]
    private static partial void LogMigratedOnStartup(ILogger logger);
}
