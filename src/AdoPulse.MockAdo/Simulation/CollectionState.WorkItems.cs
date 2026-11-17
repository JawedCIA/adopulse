namespace AdoPulse.MockAdo.Simulation;

// The work item part of a collection (F-014), kept in its own file so other steps' changes to
// CollectionState stay separate.
public sealed partial record CollectionState
{
    public WorkItemStore WorkItems { get; init; } = WorkItemStore.Empty;
}
