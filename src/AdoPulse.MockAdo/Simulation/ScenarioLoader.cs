using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>Parses and validates scenario JSON. Errors name the field path, for example <c>pools[1].agents</c>.</summary>
public static class ScenarioLoader
{
    private const double RateTolerance = 1e-6;
    private const int MaxStepSeconds = 3600;
    private const int MaxLatencyMs = 60_000;
    private const int MaxJobMinutes = 24 * 60;
    private const double MaxWorkItemEventsPerHour = 10_000;
    private const int MaxWorkItems = 500_000;

    private static readonly JsonSerializerOptions _options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static ScenarioDefinition Parse(string json)
    {
        ScenarioDefinition? scenario;
        try
        {
            scenario = JsonSerializer.Deserialize<ScenarioDefinition>(json, _options);
        }
        catch (JsonException error)
        {
            throw new ScenarioValidationException([Describe(error)]);
        }

        if (scenario is null)
        {
            throw new ScenarioValidationException(["(root): the scenario is empty"]);
        }

        var errors = Validate(scenario);
        return errors.Count == 0 ? scenario : throw new ScenarioValidationException(errors);
    }

    private static string Describe(JsonException error)
    {
        var path = (error.Path ?? "$").TrimStart('$').TrimStart('.');
        var message = error.Message;
        var cut = message.IndexOf(" Path:", StringComparison.Ordinal);
        return $"{(path.Length == 0 ? "(root)" : path)}: {(cut < 0 ? message : message[..cut])}";
    }

    private static List<string> Validate(ScenarioDefinition scenario)
    {
        var errors = new List<string>();
        NotBlank(errors, "name", scenario.Name);
        Range(errors, "stepSeconds", scenario.StepSeconds, 1, MaxStepSeconds);
        if (NotEmpty(errors, "collections", scenario.Collections))
        {
            Unique(errors, "collections", scenario.Collections.Select(collection => collection?.Name));
            for (var i = 0; i < scenario.Collections.Count; i++)
            {
                ValidateCollection(errors, $"collections[{i}]", scenario.Collections[i]);
            }
        }
        // F-081: pools are the server's, so they sit at the top level and their names are unique server-wide.
        if (NotEmpty(errors, "pools", scenario.Pools))
        {
            Unique(errors, "pools", scenario.Pools.Select(pool => pool?.Name));
            for (var i = 0; i < scenario.Pools.Count; i++)
            {
                ValidatePool(errors, $"pools[{i}]", scenario.Pools[i]);
            }
        }
        Rate(errors, "agentOfflineChancePerHour", scenario.AgentOfflineChancePerHour);
        Rate(errors, "agentDisableChancePerHour", scenario.AgentDisableChancePerHour);
        ValidateChaos(errors, "chaos", scenario.Chaos);
        return errors;
    }

    private static void ValidateCollection(List<string> errors, string path, CollectionScenario? collection)
    {
        if (collection is null)
        {
            errors.Add($"{path}: must not be null");
            return;
        }

        NotBlank(errors, $"{path}.name", collection.Name);
        if (NotEmpty(errors, $"{path}.projects", collection.Projects))
        {
            Unique(errors, $"{path}.projects", collection.Projects);
            for (var i = 0; i < collection.Projects.Count; i++)
            {
                NotBlank(errors, $"{path}.projects[{i}]", collection.Projects[i]);
            }
        }
        for (var i = 0; i < (collection.PendingProjects?.Count ?? 0); i++)
        {
            var pending = collection.PendingProjects![i];
            var at = $"{path}.pendingProjects[{i}]";
            if (pending is null)
            {
                errors.Add($"{at}: must not be null");
                continue;
            }
            NotBlank(errors, $"{at}.name", pending.Name);
            if (collection.Projects is { } names && names.Contains(pending.Name, StringComparer.OrdinalIgnoreCase))
            {
                errors.Add($"{at}.name: '{pending.Name}' is already a wellFormed project in this collection");
            }
            if (!PendingProjectScenario.States.Contains(pending.State))
            {
                errors.Add($"{at}.state: must be {string.Join(", ", PendingProjectScenario.States)}");
            }
            if (pending.HoursAgo is < 0 or > 24 * 365 || double.IsNaN(pending.HoursAgo))
            {
                errors.Add($"{at}.hoursAgo: must be between 0 and 8760");
            }
        }
        AtLeastZero(errors, $"{path}.definitionsPerProject", collection.DefinitionsPerProject);
        AtLeastZero(errors, $"{path}.buildsPerHour", collection.BuildsPerHour);
        AtLeastZero(errors, $"{path}.historicalBuilds", collection.HistoricalBuilds);
        if (collection.PullRequestsPerHour is < 0 or > MaxPullRequestsPerHour || double.IsNaN(collection.PullRequestsPerHour))
        {
            errors.Add($"{path}.pullRequestsPerHour: must be between 0 and {MaxPullRequestsPerHour.ToString(CultureInfo.InvariantCulture)}");
        }
        if (collection.Environments is null)
        {
            errors.Add($"{path}.environments: must not be null");
        }
        else
        {
            Unique(errors, $"{path}.environments", collection.Environments);
            for (var i = 0; i < collection.Environments.Count; i++)
            {
                NotBlank(errors, $"{path}.environments[{i}]", collection.Environments[i]);
            }
        }
        if (collection.PushesPerHour is < 0 or > MaxPullRequestsPerHour || double.IsNaN(collection.PushesPerHour))
        {
            errors.Add($"{path}.pushesPerHour: must be between 0 and {MaxPullRequestsPerHour.ToString(CultureInfo.InvariantCulture)}");
        }
        if (collection.JobMinutes is not { Count: 2 })
        {
            errors.Add($"{path}.jobMinutes: must be [minimum, maximum]");
        }
        else if (collection.JobMinutes[0] < 1 || collection.JobMinutes[0] > collection.JobMinutes[1] || collection.JobMinutes[1] > MaxJobMinutes)
        {
            errors.Add($"{path}.jobMinutes: must satisfy 1 <= minimum <= maximum <= {MaxJobMinutes.ToString(CultureInfo.InvariantCulture)}");
        }
        ValidateOutcomes(errors, $"{path}.outcomes", collection.Outcomes);
        if (collection.WorkItems is null)
        {
            errors.Add($"{path}.workItems: must not be null");
        }
        else
        {
            Range(errors, $"{path}.workItems.count", collection.WorkItems.Count, 0, MaxWorkItems);
            Rate(errors, $"{path}.workItems.attachmentRate", collection.WorkItems.AttachmentRate);
            PerHour(errors, $"{path}.workItems.createdPerHour", collection.WorkItems.CreatedPerHour);
            PerHour(errors, $"{path}.workItems.changesPerHour", collection.WorkItems.ChangesPerHour);
            foreach (var (project, process) in collection.WorkItems.Processes)
            {
                if (!collection.Projects.Contains(project, StringComparer.Ordinal))
                {
                    errors.Add($"{path}.workItems.processes.{project}: no project of that name in this collection.");
                }
                if (!WorkItemProcess.Names.Contains(process, StringComparer.Ordinal))
                {
                    errors.Add($"{path}.workItems.processes.{project}: unknown process '{process}' (use {string.Join(" or ", WorkItemProcess.Names)}).");
                }
            }
        }
    }

    private static void ValidatePool(List<string> errors, string path, PoolScenario? pool)
    {
        if (pool is null)
        {
            errors.Add($"{path}: must not be null");
            return;
        }

        NotBlank(errors, $"{path}.name", pool.Name);
        NotBlank(errors, $"{path}.osDescription", pool.OsDescription);
        AtLeastZero(errors, $"{path}.agents", pool.Agents);
        if (NotEmpty(errors, $"{path}.versions", pool.Versions))
        {
            for (var i = 0; i < pool.Versions.Count; i++)
            {
                NotBlank(errors, $"{path}.versions[{i}]", pool.Versions[i]);
            }
        }
    }

    private static void ValidateOutcomes(List<string> errors, string path, OutcomeRates? outcomes)
    {
        if (outcomes is null)
        {
            errors.Add($"{path}: must not be null");
            return;
        }

        Rate(errors, $"{path}.succeeded", outcomes.Succeeded);
        Rate(errors, $"{path}.partiallySucceeded", outcomes.PartiallySucceeded);
        Rate(errors, $"{path}.failed", outcomes.Failed);
        Rate(errors, $"{path}.canceled", outcomes.Canceled);
        var sum = outcomes.Succeeded + outcomes.PartiallySucceeded + outcomes.Failed + outcomes.Canceled;
        if (Math.Abs(sum - 1) > RateTolerance)
        {
            errors.Add($"{path}: the four rates must sum to 1, but they sum to {sum.ToString(CultureInfo.InvariantCulture)}");
        }
    }

    private static void ValidateChaos(List<string> errors, string path, ChaosScenario? chaos)
    {
        if (chaos is null)
        {
            errors.Add($"{path}: must not be null");
            return;
        }

        if (chaos.LatencyMs is not { Count: 2 })
        {
            errors.Add($"{path}.latencyMs: must be [minimum, maximum]");
        }
        else if (chaos.LatencyMs[0] < 0 || chaos.LatencyMs[0] > chaos.LatencyMs[1] || chaos.LatencyMs[1] > MaxLatencyMs)
        {
            errors.Add($"{path}.latencyMs: must satisfy 0 <= minimum <= maximum <= {MaxLatencyMs.ToString(CultureInfo.InvariantCulture)}");
        }
        Rate(errors, $"{path}.errorRate", chaos.ErrorRate);
        Rate(errors, $"{path}.rateLimitRate", chaos.RateLimitRate);
        Rate(errors, $"{path}.dropRate", chaos.DropRate);
    }

    private static void NotBlank(List<string> errors, string path, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{path}: must not be empty");
        }
    }

    private static bool NotEmpty<T>(List<string> errors, string path, IReadOnlyList<T>? values)
    {
        if (values is { Count: > 0 })
        {
            return true;
        }
        errors.Add($"{path}: must contain at least one entry");
        return false;
    }

    private static void Unique(List<string> errors, string path, IEnumerable<string?> names)
    {
        var duplicates = names
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .GroupBy(name => name!, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key);
        errors.AddRange(duplicates.Select(name => $"{path}: duplicate name '{name}'"));
    }

    private static void AtLeastZero(List<string> errors, string path, int value)
    {
        if (value < 0)
        {
            errors.Add($"{path}: must be 0 or more, got {value.ToString(CultureInfo.InvariantCulture)}");
        }
    }

    /// <summary>F-043: pull requests opened per hour across a collection, at most.</summary>
    private const double MaxPullRequestsPerHour = 100;

    private static void Range(List<string> errors, string path, int value, int minimum, int maximum)
    {
        if (value < minimum || value > maximum)
        {
            errors.Add($"{path}: must be from {minimum.ToString(CultureInfo.InvariantCulture)} to {maximum.ToString(CultureInfo.InvariantCulture)}, got {value.ToString(CultureInfo.InvariantCulture)}");
        }
    }

    private static void PerHour(List<string> errors, string path, double value)
    {
        if (double.IsNaN(value) || value < 0 || value > MaxWorkItemEventsPerHour)
        {
            errors.Add($"{path}: must be from 0 to {MaxWorkItemEventsPerHour.ToString(CultureInfo.InvariantCulture)}, got {value.ToString(CultureInfo.InvariantCulture)}");
        }
    }

    private static void Rate(List<string> errors, string path, double value)
    {
        if (double.IsNaN(value) || value < 0 || value > 1)
        {
            errors.Add($"{path}: must be from 0 to 1, got {value.ToString(CultureInfo.InvariantCulture)}");
        }
    }
}
