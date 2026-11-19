using System.Globalization;
using System.Text.RegularExpressions;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>One automated test of a pipeline's catalogue (F-042). A flaky test fails now and then for no reason.</summary>
public sealed record TestCase(string Name, string Container, bool Flaky);

/// <summary>The automated test run a completed build published (F-042): one per build, with each test's outcome.</summary>
public sealed record TestRunResult(int Id, BuildState Build, IReadOnlyList<(TestCase Test, bool Passed)> Results)
{
    public int Total => Results.Count;

    public int Passed => Results.Count(result => result.Passed);

    public int Failed => Total - Passed;
}

/// <summary>
/// Test runs (F-042), computed on request from the completed builds, never stored, so they cannot drift from the
/// builds. Pipelines of the CI, PR validation, Integration tests, and Nightly kinds run tests; each has a fixed
/// catalogue of 30 to 90 tests (seeded by its definition id), three of them flaky. A build that reached its Test
/// task publishes one run (id equal to the build id): flaky tests fail about 30% of the time, and a build that
/// failed in its Test task also has one to three real failures. Everything comes from the build's own random
/// sequence, so the same run reads the same every time.
/// </summary>
public static partial class TestRunCatalog
{
    private static readonly string[] _kinds = ["CI", "PR validation", "Integration tests", "Nightly"];
    private static readonly string[] _areas = ["Orders", "Billing", "Users", "Search", "Cache", "Auth", "Reports", "Files", "Payments", "Sync"];
    private static readonly string[] _actions = ["Create", "Update", "Delete", "Read", "Validate", "Retry", "Import", "Export"];

    private const long OutcomeSalt = 0x7465_7374; // "test"
    public const double FlakyFailureRate = 0.3;
    public const int FlakyPerPipeline = 3;

    [GeneratedRegex(@" \d+$")]
    private static partial Regex TrailingNumber();

    /// <summary>Whether a pipeline of this name runs tests: its kind (the name after the project, without a trailing number).</summary>
    public static bool RunsTests(string definitionName)
    {
        ArgumentNullException.ThrowIfNull(definitionName);
        var name = TrailingNumber().Replace(definitionName, "");
        return _kinds.Any(kind => name.EndsWith(" " + kind, StringComparison.Ordinal));
    }

    /// <summary>The pipeline's tests: the same on every call.</summary>
    public static IReadOnlyList<TestCase> Catalogue(DefinitionState definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var random = new SimulationRandom(definition.Id * 7_919L ^ OutcomeSalt);
        var count = 30 + random.Next(61);
        var flaky = new HashSet<int>();
        while (flaky.Count < FlakyPerPipeline)
        {
            flaky.Add(random.Next(count));
        }
        var container = $"{definition.Name.Replace(" ", "", StringComparison.Ordinal)}.Tests.dll";
        return [.. Enumerable.Range(0, count).Select(index =>
        {
            var area = _areas[random.Next(_areas.Length)];
            var action = _actions[random.Next(_actions.Length)];
            return flaky.Contains(index)
                ? new TestCase(string.Create(CultureInfo.InvariantCulture, $"{area}_{action}_Flaky{index:000}"), container, Flaky: true)
                : new TestCase(string.Create(CultureInfo.InvariantCulture, $"{area}_{action}_Case{index:000}"), container, Flaky: false);
        })];
    }

    /// <summary>The run a completed build published, or null when it ran no tests.</summary>
    public static TestRunResult? For(CollectionState collection, BuildState build)
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(build);
        if (!RunsTests(build.DefinitionName))
        {
            return null;
        }
        var (ran, failedThere) = BuildTimeline.TestTaskOf(build);
        if (!ran || collection.Definitions.FirstOrDefault(candidate => candidate.Id == build.DefinitionId) is not { } definition)
        {
            return null;
        }
        var catalogue = Catalogue(definition);
        var random = BuildTimeline.RandomFor(build, OutcomeSalt);
        var broken = new HashSet<int>();
        if (failedThere)
        {
            var failures = 1 + random.Next(3);
            while (broken.Count < failures)
            {
                var index = random.Next(catalogue.Count);
                if (!catalogue[index].Flaky)
                {
                    broken.Add(index);
                }
            }
        }
        var results = catalogue.Select((test, index) =>
            (test, Passed: test.Flaky ? !random.Chance(FlakyFailureRate) : !broken.Contains(index))).ToList();
        return new TestRunResult(build.Id, build, results);
    }

    /// <summary>
    /// The Analytics query AdoPulse sends for flaky tests (F-042), the only TestResultsDaily form the mock serves:
    /// results of build pipelines since a day, grouped by pipeline and test, kept where a test both passed and failed.
    /// The steps (filter, groupby with sums, then filter) follow Microsoft Learn's test analytics samples.
    /// </summary>
    public static string FlakyApply(string sinceDateSk) =>
        $"filter(Workflow eq 'Build' and DateSK ge {sinceDateSk})" +
        "/groupby((Pipeline/PipelineName, Test/TestName, Test/ContainerName), aggregate(ResultCount with sum as ResultCount, " +
        "ResultPassCount with sum as ResultPassCount, ResultFailCount with sum as ResultFailCount, ResultFlakyCount with sum as ResultFlakyCount))" +
        "/filter(ResultPassCount gt 0 and ResultFailCount gt 0)";
}
