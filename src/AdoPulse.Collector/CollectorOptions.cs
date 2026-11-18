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

    /// <summary>Running and completed builds (F-032); every 60 seconds by default.</summary>
    public JobSettings Builds { get; set; } = new() { IntervalSeconds = 60 };
}

public sealed class JobSettings
{
    public const int MinimumIntervalSeconds = 10;
    public const int MaximumIntervalSeconds = 3600;

    public bool Enabled { get; set; } = true;

    public int IntervalSeconds { get; set; } = 30;

    public TimeSpan Interval => TimeSpan.FromSeconds(IntervalSeconds);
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
        foreach (var (job, settings) in new[] { ("Agents", options.Jobs.Agents), ("Queue", options.Jobs.Queue), ("Builds", options.Jobs.Builds) })
        {
            if (settings.IntervalSeconds is < JobSettings.MinimumIntervalSeconds or > JobSettings.MaximumIntervalSeconds)
            {
                errors.Add($"Collector:Jobs:{job}:IntervalSeconds must be between {JobSettings.MinimumIntervalSeconds} and {JobSettings.MaximumIntervalSeconds}.");
            }
        }
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
