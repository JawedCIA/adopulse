namespace AdoPulse.Data;

/// <summary>
/// How many work items of one type are in one state in a project (F-040). This table is the hand-over point
/// between a source of counts and the API: the WIQL scan fills it today, the Analytics OData source (F-044)
/// can fill the same rows.
/// </summary>
public sealed class WorkItemCount
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    public required string Type { get; set; }

    public required string State { get; set; }

    public int Count { get; set; }

    public DateTimeOffset ComputedAt { get; set; }
}
