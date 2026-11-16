using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AdoPulse.Collector;

/// <summary>
/// The background loop: once a second it asks the scheduler to start whatever is due. On shutdown it
/// stops runs in flight, which are recorded as stopped.
/// </summary>
public sealed partial class CollectorService(CollectorScheduler scheduler, TimeProvider time, ILogger<CollectorService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), time);
        do
        {
            try
            {
                await scheduler.RunDueAsync(stoppingToken);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // For example the database is briefly unavailable; the next tick tries again.
                LogTickFailed(error.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await scheduler.StopAsync();
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The collector could not check for due runs ({ErrorType}).")]
    private partial void LogTickFailed(string errorType);
}
