using AdoPulse.Api.Ops;

namespace AdoPulse.Api.Insights;

/// <summary>Open pull requests in one age range: under1d, 1to3d, 3to7d, 7to30d, over30d.</summary>
public sealed record AgeBucket(string Bucket, int Count);

/// <summary>
/// Open pull requests (F-043), drafts apart: drafts are counted on their own and never as needing attention.
/// Waiting on reviewers: no vote yet that approves, rejects, or waits for the author. Changes requested: a rejection
/// or a waiting-for-author vote.
/// </summary>
public sealed record OpenPullRequests(int Total, int Drafts, int Conflicts, int WaitingOnReviewers, int ChangesRequested, IReadOnlyList<AgeBucket> Ages);

/// <summary>Pull requests closed in the window, and how long the completed ones took (null without any).</summary>
public sealed record ClosedPullRequests(int Completed, int Abandoned, double? MedianHoursToComplete, double? P90HoursToComplete);

/// <summary>One repository: its open pull requests (drafts apart), the oldest one's age, and its median time to complete in the window.</summary>
public sealed record RepositoryPullRequests(
    string Collection, string Project, string Repository, int Open, double? OldestOpenDays, int Completed, double? MedianHoursToComplete);

/// <summary>An open pull request, oldest first, with its review state as counts and a link to it.</summary>
public sealed record OpenPullRequest(
    string Collection, string Project, string Repository, int PullRequestId, string Title, DateTimeOffset CreatedDate, double AgeDays,
    bool Conflicts, int Approvals, int Rejections, int WaitingForAuthor, int RequiredWithoutVote, string Url);

/// <summary>A repository offered by the filter.</summary>
public sealed record RepositoryChoice(string Project, string Repository);

/// <summary>GET /api/insights/pull-requests (F-043).</summary>
public sealed record PullRequestsResponse(
    Guid ConnectionId,
    IReadOnlyList<CollectionFreshness> Freshness,
    string Window,
    OpenPullRequests Open,
    ClosedPullRequests Closed,
    IReadOnlyList<RepositoryPullRequests> Repositories,
    IReadOnlyList<OpenPullRequest> Oldest,
    IReadOnlyList<string> Projects,
    IReadOnlyList<RepositoryChoice> RepositoryChoices);
