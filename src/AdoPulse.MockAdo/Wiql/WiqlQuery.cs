namespace AdoPulse.MockAdo.Wiql;

/// <summary>A parsed query in the mock's WIQL subset: the selected columns, AND-ed conditions, and sort order.</summary>
public sealed record WiqlQuery(
    IReadOnlyList<WorkItemField> Columns,
    IReadOnlyList<WiqlCondition> Conditions,
    IReadOnlyList<WiqlSort> OrderBy);
