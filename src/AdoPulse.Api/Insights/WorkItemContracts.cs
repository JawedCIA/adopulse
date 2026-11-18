using AdoPulse.Api.Ops;

namespace AdoPulse.Api.Insights;

/// <summary>Work items in one state category: Proposed, InProgress, Resolved, Completed, Removed, or any other the server sent.</summary>
public sealed record CategoryCount(string Category, int Count);

/// <summary>Work items of one type in one state, with the state's category.</summary>
public sealed record StateCount(string State, string Category, int Count);

/// <summary>One work item type in a project: its total, its states, and its totals per category.</summary>
public sealed record TypeCounts(string Type, int Total, IReadOnlyList<CategoryCount> Categories, IReadOnlyList<StateCount> States);

/// <summary>
/// One project's work items. Complete is false until the project's first full pass has finished: until then
/// the numbers are a partial count.
/// </summary>
public sealed record ProjectWorkItems(
    string Collection, string Project, int Total, bool Complete, IReadOnlyList<CategoryCount> Categories, IReadOnlyList<TypeCounts> Types);

/// <summary>
/// GET /api/insights/work-items (F-040): counts by project, type, and state with categories, totals overall,
/// every project name (for the filter), whether every first pass has finished, and the items read so far by
/// passes still running.
/// </summary>
public sealed record WorkItemsResponse(
    Guid ConnectionId,
    IReadOnlyList<CollectionFreshness> Freshness,
    IReadOnlyList<string> ProjectNames,
    int Total,
    bool Complete,
    int Scanned,
    IReadOnlyList<CategoryCount> Categories,
    IReadOnlyList<ProjectWorkItems> Projects);
