namespace AdoPulse.Collector.Jobs;

/// <summary>
/// How the work items job brings one project's counts by type and state (the <c>WorkItemCounts</c> rows) up to
/// date. <see cref="WiqlScanCountSource"/> is the default; another source (Analytics OData, F-044) can replace
/// it without changing the job, the API, or the page. The job itself tracks the projects and their state
/// categories and keeps the run inside its time limit.
/// </summary>
public interface IWorkItemCountSource
{
    /// <summary>
    /// Updates the project's counts. Stops starting new reads once <paramref name="outOfTime"/> says so.
    /// Returns the number of work items read, for the run record.
    /// </summary>
    Task<int> RefreshAsync(CollectorJobContext context, string project, Func<bool> outOfTime, CancellationToken cancellationToken);
}
