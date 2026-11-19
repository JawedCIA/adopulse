namespace AdoPulse.Collector.Jobs;

/// <summary>
/// How the work items job brings one project's counts by type and state (the <c>WorkItemCounts</c> rows) up to
/// date. <see cref="WiqlScanCountSource"/> works everywhere; <see cref="AnalyticsCountSource"/> (F-044) counts on the
/// server where Analytics is available. The job picks one per profile, without changing the API or the page. The job itself tracks the projects and their state
/// categories and keeps the run inside its time limit.
/// </summary>
public interface IWorkItemCountSource
{
    /// <summary>The name stored with each project's counts: <c>wiql</c> or <c>analytics</c> (F-044).</summary>
    string Name { get; }

    /// <summary>
    /// Updates the project's counts. Stops starting new reads once <paramref name="outOfTime"/> says so.
    /// Returns the number of work items read, for the run record.
    /// </summary>
    Task<int> RefreshAsync(CollectorJobContext context, string project, Func<bool> outOfTime, CancellationToken cancellationToken);
}
