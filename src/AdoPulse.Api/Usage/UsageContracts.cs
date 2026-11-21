using AdoPulse.Api.Ops;

namespace AdoPulse.Api.Usage;

/// <summary>One UTC day of the window: how many different people were active.</summary>
public sealed record UsageDay(string Date, int People);

/// <summary>One kind of activity (workItem, build, pullRequest, push) in the window: how many people, and how many actions.</summary>
public sealed record UsageKind(string Kind, int People, int Actions);

/// <summary>The hour of the window with the most people active (then the most actions, then the latest).</summary>
public sealed record UsageHour(DateTimeOffset Start, int People, int Actions);

/// <summary>
/// GET /api/usage (F-050): counts only, never a name, account, or id. Active people in the last 24 hours, 7 days, and
/// 30 days (whatever the window), and for the window: people per day, per kind of activity, and the busiest hour.
/// </summary>
public sealed record UsageResponse(
    Guid ConnectionId,
    IReadOnlyList<CollectionFreshness> Freshness,
    string Window,
    int ActiveLast24Hours,
    int ActiveLast7Days,
    int ActiveLast30Days,
    IReadOnlyList<UsageDay> Days,
    IReadOnlyList<UsageKind> Kinds,
    UsageHour? BusiestHour,
    IReadOnlyList<string> Projects);

/// <summary>Actions per kind of activity.</summary>
public sealed record UsageActions(int WorkItem, int Build, int PullRequest, int Push);

/// <summary>One person active in the window (Admin only): who, how much of each kind, and when last active (the hour).</summary>
public sealed record UsagePerson(string DisplayName, string Account, int Actions, UsageActions ByKind, DateTimeOffset LastActive);

/// <summary>
/// GET /api/admin/usage/people (F-050, Admin only): people active in the window, busiest first, at most
/// <see cref="UsageQueries.PeopleListed"/> (<see cref="Truncated"/> when there were more), and the link to the server's
/// own activity log page (<c>{base URL}/_oi/</c>, Server administration FAQ), built from the profile's base URL.
/// </summary>
public sealed record UsagePeopleResponse(
    Guid ConnectionId, string Window, IReadOnlyList<UsagePerson> People, bool Truncated, string ActivityLogUrl);
