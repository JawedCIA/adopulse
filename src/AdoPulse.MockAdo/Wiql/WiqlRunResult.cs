using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Wiql;

/// <summary>Either the matching work items in result order, or an <see cref="Error"/> message for a 400 response.</summary>
public sealed record WiqlRunResult(IReadOnlyList<WorkItemState>? Items, string? Error);
