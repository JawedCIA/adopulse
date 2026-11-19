namespace AdoPulse.Data;

/// <summary>
/// An automated test run (F-042), recorded once: its pipeline (definition id and name, from the build), build,
/// state, the test counts Runs - Query reports, when it completed, and how long it took. No titles, no people.
/// </summary>
public sealed class TestRunRecord
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    /// <summary>Unique per profile and collection.</summary>
    public int RunId { get; set; }

    public required string Project { get; set; }

    public int DefinitionId { get; set; }

    public required string PipelineName { get; set; }

    public int BuildId { get; set; }

    public required string State { get; set; }

    public int Total { get; set; }

    public int Passed { get; set; }

    /// <summary>Runs - Query's unanalyzedTests: "Number of failed tests in the run."</summary>
    public int Failed { get; set; }

    public int NotApplicable { get; set; }

    public int Incomplete { get; set; }

    public DateTimeOffset CompletedDate { get; set; }

    public double? DurationSeconds { get; set; }
}
