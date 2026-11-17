using System.Collections.Immutable;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// A collection's work items, by id: <see cref="Items"/>[id - 1], since ids are collection-wide and
/// handed out in order. An immutable list, so a step that changes a few items does not copy them all.
/// </summary>
public sealed record WorkItemStore(ImmutableList<WorkItemState> Items, ImmutableArray<WorkItemUser> Users, int NextAttachmentId)
{
    public static WorkItemStore Empty { get; } = new([], [], 1);

    public WorkItemState? Find(int id) => id >= 1 && id <= Items.Count ? Items[id - 1] : null;
}
