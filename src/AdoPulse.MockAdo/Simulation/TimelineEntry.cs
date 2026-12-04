namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// One record of a build timeline at a moment in time. Times and result are null until they happen. A Task record may
/// refer to the task it runs (F-085).
/// </summary>
public sealed record TimelineEntry(
    Guid Id,
    Guid? ParentId,
    string Type,
    string Name,
    int Order,
    TimelineState State,
    TimelineResult? Result,
    DateTimeOffset? StartTime,
    DateTimeOffset? FinishTime,
    DateTimeOffset LastModified,
    string? WorkerName,
    int ErrorCount,
    int WarningCount,
    TaskRef? Task = null);
