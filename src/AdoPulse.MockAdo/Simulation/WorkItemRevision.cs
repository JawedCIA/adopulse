namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// One revision of a work item: revision 1 creates it in its first state; each later one either moves it to
/// <see cref="State"/> or adds <see cref="Attachment"/>. <see cref="ChangedDate"/> is when it was saved.
/// </summary>
public sealed record WorkItemRevision(
    int Rev,
    DateTimeOffset ChangedDate,
    int UserIndex,
    string? State,
    WorkItemAttachment? Attachment);
