using AdoPulse.Api.Ops;

namespace AdoPulse.Api.Insights;

/// <summary>Test results over the window: runs, tests, and the pass rate (passed out of total minus not applicable; null when none count).</summary>
public sealed record TestSummary(int Runs, int Total, int Passed, int Failed, int NotApplicable, double? PassRate);

/// <summary>One pipeline's test runs in the window.</summary>
public sealed record PipelineTests(string Collection, string Project, int DefinitionId, string PipelineName, int Runs, int Total, int Passed, int Failed, double? PassRate);

/// <summary>One UTC day of the window: runs completed that day and their pass rate (null without runs).</summary>
public sealed record TestTrendPoint(string Date, int Runs, double? PassRate);

/// <summary>
/// A test that both passed and failed on one pipeline in the window (F-042): flakiness is failures out of its
/// results; flaky marks are results the server itself marked flaky (an Azure DevOps Services feature).
/// </summary>
public sealed record FlakyTestItem(
    string Collection, string Project, string PipelineName, string TestName, string ContainerName, int Passed, int Failed, double Flakiness, int FlakyMarks);

/// <summary>Flaky tests need Analytics: <see cref="Available"/> is false where the last Test connection did not find it.</summary>
public sealed record FlakyTests(bool Available, int Count, IReadOnlyList<FlakyTestItem> Tests);

/// <summary>A pipeline offered by the filter.</summary>
public sealed record TestPipelineChoice(string Project, int DefinitionId, string PipelineName);

/// <summary>GET /api/insights/tests (F-042).</summary>
public sealed record TestsResponse(
    Guid ConnectionId,
    IReadOnlyList<CollectionFreshness> Freshness,
    string Window,
    TestSummary Summary,
    IReadOnlyList<PipelineTests> Pipelines,
    IReadOnlyList<TestTrendPoint> Trend,
    FlakyTests Flaky,
    IReadOnlyList<string> Projects,
    IReadOnlyList<TestPipelineChoice> PipelineChoices);
