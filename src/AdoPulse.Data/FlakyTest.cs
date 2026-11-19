namespace AdoPulse.Data;

/// <summary>
/// A test that both passed and failed on one pipeline within a window (F-042), from Analytics: the latest
/// snapshot per project and window (7 or 30 days), replaced whenever the tests job refreshes it.
/// </summary>
public sealed class FlakyTest
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    public int WindowDays { get; set; }

    public required string PipelineName { get; set; }

    public required string TestName { get; set; }

    public required string ContainerName { get; set; }

    public int Passed { get; set; }

    public int Failed { get; set; }

    /// <summary>Analytics' ResultFlakyCount: results the server itself marked flaky (a Services feature; often 0).</summary>
    public int FlakyMarked { get; set; }

    public DateTimeOffset ComputedAt { get; set; }
}
