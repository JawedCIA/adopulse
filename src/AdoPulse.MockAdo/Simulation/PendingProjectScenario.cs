namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// A project stuck in a state other than wellFormed (F-051): new, createPending, or deleting, last updated
/// <see cref="HoursAgo"/> hours before the simulation's current time. Listed only through Projects - List
/// stateFilter (its state, or all); every other route knows only the wellFormed projects.
/// </summary>
public sealed record PendingProjectScenario
{
    public static readonly IReadOnlyList<string> States = ["new", "createPending", "deleting"];

    public required string Name { get; init; }

    public required string State { get; init; }

    public required double HoursAgo { get; init; }
}
