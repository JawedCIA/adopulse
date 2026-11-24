using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Alerting;

/// <summary>
/// Runs the alert engine for every connection every <see cref="AlertingOptions.IntervalSeconds"/> (F-061), the first
/// time one interval after startup. Not while the build generates the OpenAPI document.
/// </summary>
public sealed partial class AlertingBackgroundService(
    IServiceScopeFactory scopes, IOptions<AlertingOptions> options, TimeProvider time, ILogger<AlertingBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled || Documentation.OpenApiDocumentGeneration.IsRunning)
        {
            return;
        }
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.IntervalSeconds), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
                var engine = scope.ServiceProvider.GetRequiredService<AlertEngine>();
                foreach (var profile in await db.ConnectionProfiles.AsNoTracking().ToListAsync(stoppingToken))
                {
                    await engine.RunAsync(profile, stoppingToken);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Failed(logger, error.GetType().Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Alert evaluation failed ({Error}); it runs again at the next interval.")]
    private static partial void Failed(ILogger logger, string error);
}
