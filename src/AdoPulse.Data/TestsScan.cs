namespace AdoPulse.Data;

/// <summary>
/// Where the tests job stands in one project (F-042): runs last updated from <see cref="UpdatedSince"/> on are
/// read next, and when the flaky tests were last refreshed (null: never, or Analytics is not available).
/// </summary>
public sealed class TestsScan
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    public DateTimeOffset UpdatedSince { get; set; }

    public DateTimeOffset? FlakyRefreshedAt { get; set; }

    /// <summary>When a run last read this project's test runs up to its own time (null: not yet).</summary>
    public DateTimeOffset? ReadThroughAt { get; set; }
}
