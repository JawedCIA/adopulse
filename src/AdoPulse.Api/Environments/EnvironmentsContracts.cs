using AdoPulse.Api.Ops;

namespace AdoPulse.Api.Environments;

/// <summary>The newest deployment stored for an environment (any result).</summary>
public sealed record LastDeployment(DateTimeOffset FinishTime, string Pipeline, string Result);

/// <summary>
/// One environment of one project: finished deployments in the window (canceled and skipped left out), the share
/// that succeeded (succeeded or succeededWithIssues), the newest deployment stored, and the median hours between
/// successful deployments in the window (null with fewer than two).
/// </summary>
/// <see cref="Kind"/> is yaml (an Azure DevOps environment) or release (a classic release stage, with its
/// <see cref="Rank"/> in <see cref="ReleasePipeline"/>).
public sealed record EnvironmentSummary(
    string Collection, string Project, string Kind, int EnvironmentId, string Name, int Deployments, double? SuccessRate, LastDeployment? LastDeployment,
    double? MedianHoursBetween, int? Rank, string? ReleasePipeline, string Tier);

/// <summary>Environments in one tier (F-068): how many, their deployments, success rate, and per week.</summary>
public sealed record EnvironmentTierSummary(string Tier, int Environments, int Deployments, double? SuccessRate, IReadOnlyList<int> Weekly);

/// <summary>
/// The stages of one project's YAML environments, or of one classic release pipeline, in order: classic stages by
/// their rank; YAML environments, which Azure DevOps keeps no order for, by their names (<see cref="OrderFromNames"/>).
/// </summary>
public sealed record EnvironmentFlow(
    string Collection, string Project, string Kind, string? Pipeline, bool OrderFromNames, IReadOnlyList<EnvironmentSummary> Stages);

/// <summary>Environments sharing a name (ignoring case) across projects: how many, their deployments, and per week.</summary>
public sealed record EnvironmentNameSummary(string Name, int Environments, int Deployments, double? SuccessRate, IReadOnlyList<int> Weekly);

/// <summary>
/// GET /api/insights/environments (F-067): YAML environments and classic release stages. <see cref="Weeks"/> are UTC weeks from Monday, from the week holding the
/// window's start to this one; each name's <see cref="EnvironmentNameSummary.Weekly"/> counts deployments in them.
/// </summary>
public sealed record EnvironmentsResponse(
    Guid ConnectionId, IReadOnlyList<CollectionFreshness> Freshness, string Window, IReadOnlyList<EnvironmentSummary> Environments,
    IReadOnlyList<EnvironmentNameSummary> Names, IReadOnlyList<string> Weeks, IReadOnlyList<string> EnvironmentNames, IReadOnlyList<string> Projects,
    IReadOnlyList<EnvironmentFlow> Flows, IReadOnlyList<string> Collections, IReadOnlyList<EnvironmentTierSummary> Tiers);
