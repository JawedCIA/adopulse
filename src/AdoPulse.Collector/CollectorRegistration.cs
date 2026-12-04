using AdoPulse.Collector.Jobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector;

public static class CollectorRegistration
{
    /// <summary>
    /// The collector's settings, jobs, scheduler, and status query. With <paramref name="runInBackground"/>
    /// the scheduler also runs on its own (the API in InProcess mode, or the standalone worker). The host
    /// supplies <see cref="IAdoClientFactory"/> and the database context.
    /// </summary>
    public static IServiceCollection AddAdoPulseCollector(this IServiceCollection services, IConfiguration configuration, bool runInBackground)
    {
        services.AddOptions<CollectorOptions>()
            .Bind(configuration.GetSection(CollectorOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<CollectorOptions>, CollectorOptionsValidator>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ICollectorJob, AgentsJob>();
        services.AddSingleton<ICollectorJob, QueueJob>();
        services.AddSingleton<ICollectorJob, BuildsJob>();
        services.AddSingleton<IWorkItemCountSource, WiqlScanCountSource>();
        services.AddSingleton<IWorkItemCountSource, AnalyticsCountSource>();
        services.AddSingleton<ICollectorJob, WorkItemsJob>();
        services.AddSingleton<ICollectorJob, TestsJob>();
        services.AddSingleton<ICollectorJob, PullRequestsJob>();
        services.AddSingleton<ICollectorJob, AttachmentsJob>();
        services.AddSingleton<Platform.PlatformMetrics>();
        services.AddSingleton<ICollectorJob, PlatformJob>();
        services.AddSingleton<ICollectorJob, UsageJob>();
        services.AddSingleton<ICollectorJob, EnvironmentsJob>();
        services.AddSingleton<ICollectorJob, InventoryJob>();
        services.AddSingleton<ICollectorJob, TaskUsageJob>();
        services.AddSingleton<ICollectorJob, ActiveDeploymentsJob>();
        services.AddSingleton<CollectorScheduler>();
        services.AddScoped<CollectorStatusQuery>();
        if (runInBackground)
        {
            services.AddHostedService<CollectorService>();
        }
        return services;
    }
}
