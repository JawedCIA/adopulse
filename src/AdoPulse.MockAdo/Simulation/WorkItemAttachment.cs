namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// A file attached to a work item. The revision that adds it sets authorizedDate; the file was uploaded
/// (<see cref="ResourceCreatedDate"/>) shortly before and last modified (<see cref="ResourceModifiedDate"/>)
/// earlier still, as in the Learn sample for Updates - List.
/// </summary>
public sealed record WorkItemAttachment(
    int Id,
    Guid FileId,
    string Name,
    long Size,
    DateTimeOffset ResourceCreatedDate,
    DateTimeOffset ResourceModifiedDate);
