using AdoPulse.Data;

namespace AdoPulse.Api.Database;

/// <summary>Runs the retention purge once a day. A failed run is logged and retried the next day.</summary>
public sealed partial class RetentionBackgroundService(
    IServiceScopeFactory scopes, TimeProvider time, ILogger<RetentionBackgroundService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var result = await scope.ServiceProvider.GetRequiredService<RetentionService>().PurgeAsync(stoppingToken);
                LogPurged(logger, result.AgentSnapshotsDeleted, result.CollectorRunsDeleted);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogPurgeFailed(logger, error.GetType().Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Retention removed {AgentSnapshots} agent snapshots and {CollectorRuns} collector runs.")]
    private static partial void LogPurged(ILogger logger, int agentSnapshots, int collectorRuns);

    // Only the exception type: database exceptions can carry server names in their messages.
    [LoggerMessage(Level = LogLevel.Error, Message = "Retention failed with {ErrorType}; it will run again on the next interval.")]
    private static partial void LogPurgeFailed(ILogger logger, string errorType);
}
