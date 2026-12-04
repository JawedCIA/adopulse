using Microsoft.Extensions.Options;

namespace AdoPulse.Collector;

/// <summary>Where the collector runs (docs/ARCHITECTURE.md, Hosting the collector).</summary>
public static class CollectorModes
{
    /// <summary>Inside the API process (the default, one deployable).</summary>
    public const string InProcess = "InProcess";

    /// <summary>In its own worker, started with <c>AdoPulse.Api collector</c>; the API does not collect.</summary>
    public const string Standalone = "Standalone";

    /// <summary>Nowhere: nothing is collected.</summary>
    public const string Disabled = "Disabled";

    public static IReadOnlyList<string> All { get; } = [InProcess, Standalone, Disabled];
}

/// <summary>Section Collector.</summary>
public sealed class CollectorOptions
{
    public const string SectionName = "Collector";

    public string Mode { get; set; } = CollectorModes.InProcess;

    /// <summary>A run that takes longer is stopped and recorded as failed.</summary>
    public int RunTimeoutSeconds { get; set; } = 120;

    /// <summary>Runs that may go on at the same time, across all profiles and jobs.</summary>
    public int MaxConcurrentRuns { get; set; } = 4;

    public CollectorJobsOptions Jobs { get; set; } = new();
}

/// <summary>Section Collector:Jobs: one entry per job type.</summary>
public sealed class CollectorJobsOptions
{
    public JobSettings Agents { get; set; } = new();

    /// <summary>Queue depth and job waits (F-031).</summary>
    public JobSettings Queue { get; set; } = new();

    /// <summary>Running and completed builds (F-032) and failure details (F-033); every 60 seconds by default.</summary>
    public BuildsJobSettings Builds { get; set; } = new() { IntervalSeconds = 60 };

    /// <summary>Recently attached files (F-041); every 15 minutes by default.</summary>
    public AttachmentsJobSettings Attachments { get; set; } = new() { IntervalSeconds = 900 };

    /// <summary>Pull requests (F-043); every 5 minutes by default.</summary>
    public PullRequestsJobSettings PullRequests { get; set; } = new() { IntervalSeconds = 300 };

    /// <summary>Test runs and flaky tests (F-042); every 5 minutes by default.</summary>
    public JobSettings Tests { get; set; } = new() { IntervalSeconds = 300 };

    /// <summary>Work item counts (F-040); every 15 minutes by default.</summary>
    public WorkItemsJobSettings WorkItems { get; set; } = new() { IntervalSeconds = 900 };

    /// <summary>Collector:Jobs:Usage: who was active (F-050).</summary>
    public UsageJobSettings Usage { get; set; } = new() { IntervalSeconds = 900 };

    /// <summary>Collector:Jobs:Environments: deployments to environments (F-067).</summary>
    public EnvironmentsJobSettings Environments { get; set; } = new() { IntervalSeconds = 900 };

    /// <summary>Collector:Jobs:Platform: availability checks, request totals, and pending projects (F-051).</summary>
    public JobSettings Platform { get; set; } = new() { IntervalSeconds = 60 };

    /// <summary>
    /// Collector:Jobs:Inventory: the platform inventory (F-076). It ticks every 15 minutes, so a new connection's first
    /// pass starts soon after its Test connection, and reads every project at most once a day (a full pass), resuming
    /// where a run stopped; a tick between passes sends no request.
    /// </summary>
    public InventoryJobSettings Inventory { get; set; } = new() { IntervalSeconds = 900 };

    /// <summary>
    /// Collector:Jobs:TaskUsage: the tasks each pipeline uses (F-085). It ticks every 15 minutes, so a new connection's
    /// pipelines are read soon after the builds job stores their runs, and reads a pipeline again only after a newer run
    /// and at most every <see cref="TaskUsageJobSettings.MinHoursBetweenReads"/>.
    /// </summary>
    public TaskUsageJobSettings TaskUsage { get; set; } = new() { IntervalSeconds = 900 };

    /// <summary>
    /// Collector:Jobs:ActiveDeployments: deployments in progress and waiting (F-088). It ticks every minute, as most
    /// deployments start and finish within a few minutes.
    /// </summary>
    public ActiveDeploymentsJobSettings ActiveDeployments { get; set; } = new() { IntervalSeconds = 60 };
}

public class JobSettings
{
    public const int MinimumIntervalSeconds = 10;
    public const int MaximumIntervalSeconds = 3600;

    public bool Enabled { get; set; } = true;

    public int IntervalSeconds { get; set; } = 30;

    public TimeSpan Interval => TimeSpan.FromSeconds(IntervalSeconds);
}

/// <summary>Collector:Jobs:Builds: the builds job, with how many failed builds' timelines one run may read.</summary>
public sealed class BuildsJobSettings : JobSettings
{
    /// <summary>
    /// Failed builds whose failing stage, job, and task are read in one run, per collection (default 200). A burst
    /// of failures is read over several runs, newest first.
    /// </summary>
    public int MaxFailureDetailsPerRun { get; set; } = 200;
}

/// <summary>Collector:Jobs:Attachments: the attachments job, with how many work items one run may read per project.</summary>
public sealed class AttachmentsJobSettings : JobSettings
{
    public const int MinimumWorkItemsPerRun = 200;

    /// <summary>Work items with attachments read per project in one run (default 2,000); an unfinished read continues next run.</summary>
    public int MaxWorkItemsPerRun { get; set; } = 2000;

    public const int MinimumInspectionsPerRun = 10;

    /// <summary>
    /// Read each new attachment's first 512 bytes to tell its real type and flag a name that does not fit (F-045,
    /// default on). Off, no attachment content is read.
    /// </summary>
    public bool InspectContent { get; set; } = true;

    /// <summary>Attachments inspected per collection in one run (default 500); the rest wait for the next run.</summary>
    public int MaxInspectionsPerRun { get; set; } = 500;
}

/// <summary>Collector:Jobs:TaskUsage (F-085).</summary>
public sealed class TaskUsageJobSettings : JobSettings
{
    public const int MinimumTimelinesPerRun = 10;

    /// <summary>Timelines read per collection in one run (default 200); the rest wait for the next run.</summary>
    public int MaxTimelinesPerRun { get; set; } = 200;

    /// <summary>Hours before a pipeline already read is read again for a newer run (default 6, at least 1).</summary>
    public int MinHoursBetweenReads { get; set; } = 6;
}

/// <summary>Collector:Jobs:ActiveDeployments (F-088).</summary>
public sealed class ActiveDeploymentsJobSettings : JobSettings
{
    public const int MinimumReadsPerRun = 10;

    /// <summary>
    /// Requests per collection in one run (default 200); the projects not reached wait for the next run. A run never
    /// stops inside a project, and the first project of a run is read whole even when it needs more.
    /// </summary>
    public int MaxReadsPerRun { get; set; } = 200;
}

/// <summary>Collector:Jobs:Inventory (F-076).</summary>
public sealed class InventoryJobSettings : JobSettings
{
    /// <summary>Hours between full passes over a collection's projects (default 24, at least 1).</summary>
    public int FullPassHours { get; set; } = 24;
}

/// <summary>Collector:Jobs:Environments: the environments job (F-067), with how many records one run may store.</summary>
public sealed class EnvironmentsJobSettings : JobSettings
{
    public const int MinimumRecordsPerRun = 200;

    /// <summary>Records newly stored per run across the collection, for YAML and again for classic releases; the rest come in later runs.</summary>
    public int MaxRecordsPerRun { get; set; } = 5000;
}

/// <summary>Collector:Jobs:Usage: the usage job (F-050), with how many items of each kind one run may read per project.</summary>
public sealed class UsageJobSettings : JobSettings
{
    public const int MinimumItemsPerRun = 200;

    /// <summary>Items of each kind read per project in one run (default 5,000); work items and builds continue next run.</summary>
    public int MaxItemsPerRun { get; set; } = 5000;
}

/// <summary>Collector:Jobs:PullRequests: the pull requests job, with how many closed ones one run may read per project.</summary>
public sealed class PullRequestsJobSettings : JobSettings
{
    public const int MinimumClosedPerRun = 100;

    /// <summary>Completed and abandoned pull requests read per project in one run (default 1,000); a backlog continues next run.</summary>
    public int MaxClosedPerRun { get; set; } = 1000;
}

/// <summary>Collector:Jobs:WorkItems: the work items job, with how much one run may read per project.</summary>
public sealed class WorkItemsJobSettings : JobSettings
{
    public const int MinimumItemsPerRun = 200;

    /// <summary>
    /// Work items read per project in one run (default 20,000). A larger project is read over several runs,
    /// each continuing where the last stopped.
    /// </summary>
    public int MaxItemsPerProjectPerRun { get; set; } = 20_000;

    /// <summary>The ways work items can be counted (F-044).</summary>
    public static readonly IReadOnlyList<string> Sources = ["Auto", "Analytics", "Wiql"];

    /// <summary>
    /// Where counts come from (F-044): Auto (the default) uses Analytics where the last Test connection found it
    /// available and the WIQL scan otherwise; Analytics or Wiql forces one.
    /// </summary>
    public string Source { get; set; } = "Auto";
}

/// <summary>Refuses settings that cannot work, each with the setting's full name.</summary>
public sealed class CollectorOptionsValidator : IValidateOptions<CollectorOptions>
{
    public ValidateOptionsResult Validate(string? name, CollectorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var errors = new List<string>();
        if (!CollectorModes.All.Contains(options.Mode, StringComparer.Ordinal))
        {
            errors.Add($"Collector:Mode must be {string.Join(", ", CollectorModes.All)}, not '{options.Mode}'.");
        }
        if (options.RunTimeoutSeconds is < 1 or > 3600)
        {
            errors.Add("Collector:RunTimeoutSeconds must be between 1 and 3600.");
        }
        if (options.MaxConcurrentRuns is < 1 or > 64)
        {
            errors.Add("Collector:MaxConcurrentRuns must be between 1 and 64.");
        }
        foreach (var (job, settings) in new[] { ("Agents", options.Jobs.Agents), ("Queue", options.Jobs.Queue), ("Builds", (JobSettings)options.Jobs.Builds), ("WorkItems", (JobSettings)options.Jobs.WorkItems), ("Tests", options.Jobs.Tests), ("PullRequests", (JobSettings)options.Jobs.PullRequests), ("Attachments", (JobSettings)options.Jobs.Attachments), ("Platform", options.Jobs.Platform), ("Usage", (JobSettings)options.Jobs.Usage), ("Environments", (JobSettings)options.Jobs.Environments), ("Inventory", (JobSettings)options.Jobs.Inventory), ("TaskUsage", (JobSettings)options.Jobs.TaskUsage), ("ActiveDeployments", (JobSettings)options.Jobs.ActiveDeployments) })
        {
            if (settings.IntervalSeconds is < JobSettings.MinimumIntervalSeconds or > JobSettings.MaximumIntervalSeconds)
            {
                errors.Add($"Collector:Jobs:{job}:IntervalSeconds must be between {JobSettings.MinimumIntervalSeconds} and {JobSettings.MaximumIntervalSeconds}.");
            }
        }
        if (options.Jobs.Attachments.MaxWorkItemsPerRun < AttachmentsJobSettings.MinimumWorkItemsPerRun)
        {
            errors.Add($"Collector:Jobs:Attachments:MaxWorkItemsPerRun must be at least {AttachmentsJobSettings.MinimumWorkItemsPerRun}.");
        }
        if (options.Jobs.Usage.MaxItemsPerRun < UsageJobSettings.MinimumItemsPerRun)
        {
            errors.Add($"Collector:Jobs:Usage:MaxItemsPerRun must be at least {UsageJobSettings.MinimumItemsPerRun}.");
        }
        if (options.Jobs.Attachments.MaxInspectionsPerRun < AttachmentsJobSettings.MinimumInspectionsPerRun)
        {
            errors.Add($"Collector:Jobs:Attachments:MaxInspectionsPerRun must be at least {AttachmentsJobSettings.MinimumInspectionsPerRun}.");
        }
        if (options.Jobs.Inventory.FullPassHours < 1)
        {
            errors.Add("Collector:Jobs:Inventory:FullPassHours must be at least 1.");
        }
        if (options.Jobs.Environments.MaxRecordsPerRun < EnvironmentsJobSettings.MinimumRecordsPerRun)
        {
            errors.Add($"Collector:Jobs:Environments:MaxRecordsPerRun must be at least {EnvironmentsJobSettings.MinimumRecordsPerRun}.");
        }
        if (options.Jobs.PullRequests.MaxClosedPerRun < PullRequestsJobSettings.MinimumClosedPerRun)
        {
            errors.Add($"Collector:Jobs:PullRequests:MaxClosedPerRun must be at least {PullRequestsJobSettings.MinimumClosedPerRun}.");
        }
        if (options.Jobs.TaskUsage.MaxTimelinesPerRun < TaskUsageJobSettings.MinimumTimelinesPerRun)
        {
            errors.Add($"Collector:Jobs:TaskUsage:MaxTimelinesPerRun must be at least {TaskUsageJobSettings.MinimumTimelinesPerRun}.");
        }
        if (options.Jobs.ActiveDeployments.MaxReadsPerRun < ActiveDeploymentsJobSettings.MinimumReadsPerRun)
        {
            errors.Add($"Collector:Jobs:ActiveDeployments:MaxReadsPerRun must be at least {ActiveDeploymentsJobSettings.MinimumReadsPerRun}.");
        }
        if (options.Jobs.TaskUsage.MinHoursBetweenReads < 1)
        {
            errors.Add("Collector:Jobs:TaskUsage:MinHoursBetweenReads must be at least 1.");
        }
        if (options.Jobs.Builds.MaxFailureDetailsPerRun < 1)
        {
            errors.Add("Collector:Jobs:Builds:MaxFailureDetailsPerRun must be at least 1.");
        }
        if (!WorkItemsJobSettings.Sources.Contains(options.Jobs.WorkItems.Source, StringComparer.OrdinalIgnoreCase))
        {
            errors.Add($"Collector:Jobs:WorkItems:Source must be one of {string.Join(", ", WorkItemsJobSettings.Sources)}.");
        }
        if (options.Jobs.WorkItems.MaxItemsPerProjectPerRun < WorkItemsJobSettings.MinimumItemsPerRun)
        {
            errors.Add($"Collector:Jobs:WorkItems:MaxItemsPerProjectPerRun must be at least {WorkItemsJobSettings.MinimumItemsPerRun}.");
        }
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
