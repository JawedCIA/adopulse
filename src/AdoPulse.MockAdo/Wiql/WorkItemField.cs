namespace AdoPulse.MockAdo.Wiql;

/// <summary>
/// A work item field the mock knows. <see cref="Name"/> is the friendly name from Microsoft Learn's work item
/// field index (https://learn.microsoft.com/en-us/azure/devops/boards/work-items/guidance/work-item-field).
/// <see cref="InWiql"/> fields may appear in a WIQL SELECT, WHERE, or ORDER BY; the others only in the
/// <c>fields</c> parameter of the work items list.
/// </summary>
public sealed record WorkItemField(string ReferenceName, string Name, WiqlFieldKind Kind, bool InWiql);
