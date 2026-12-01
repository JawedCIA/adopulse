namespace AdoPulse.Data;

/// <summary>
/// What the inventory job (F-076) found about one team project in its latest pass: counts, and the facts behind the
/// "active" rule, never the verdict itself, so a changed threshold applies at once.
/// </summary>
public sealed class InventoryProject
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string ProjectId { get; set; }

    public required string Name { get; set; }

    /// <summary>Build and YAML pipeline definitions; null when the build area could not be read.</summary>
    public int? BuildPipelines { get; set; }

    /// <summary>Classic release pipelines; null when the release area could not be read.</summary>
    public int? ReleasePipelines { get; set; }

    /// <summary>Git repositories; null when the git area could not be read.</summary>
    public int? Repositories { get; set; }

    /// <summary>Whether a pipeline run finished in the 6 months before the pass.</summary>
    public bool HadRun { get; set; }

    /// <summary>Whether a work item changed in the 6 months before the pass.</summary>
    public bool HadWorkItemChange { get; set; }

    /// <summary>
    /// Commits dated after the 6-month cutoff, across the project's repositories, counted up to the cap the pass used
    /// (<see cref="CommitsCap"/>); not read at all (0) when a run or a work item change already made the project active.
    /// </summary>
    public int RecentCommits { get; set; }

    /// <summary>The commit count's cap in that pass: the threshold then in force.</summary>
    public int CommitsCap { get; set; }

    /// <summary>The display name of the project's Test Case type (reference name Microsoft.VSTS.WorkItemTypes.TestCase), if it has one.</summary>
    public string? TestCaseType { get; set; }

    public DateTimeOffset ScannedAt { get; set; }
}
