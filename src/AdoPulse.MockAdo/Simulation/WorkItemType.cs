using System.Collections.Immutable;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// A work item type of a simulated process and its workflow. <see cref="Path"/> is the forward progression,
/// first state first; <see cref="RemovedState"/> is the side exit, if the type has one.
/// <see cref="Mix"/> is the type's share of all work items and <see cref="Distribution"/> the share of each
/// state among seeded items, both as weights. <see cref="Categories"/> gives every state's category, as
/// Work Item Type States - List returns it (F-040).
/// </summary>
public sealed record WorkItemType(
    string Name,
    int Mix,
    ImmutableArray<string> Path,
    string? RemovedState,
    ImmutableArray<(string State, int Weight)> Distribution)
{
    /// <summary>State name to category: Proposed, InProgress, Resolved, Completed, or Removed.</summary>
    public ImmutableDictionary<string, string> Categories { get; init; } = ImmutableDictionary<string, string>.Empty;

    /// <summary>The type's reference name, for example Microsoft.VSTS.WorkItemTypes.Bug.</summary>
    public string ReferenceName { get; init; } = "";

    /// <summary>The type's color as six hex digits.</summary>
    public string Color { get; init; } = "";

    public string FirstState => Path[0];

    /// <summary>Every state of the type in workflow order, the removed state last.</summary>
    public IEnumerable<string> States => RemovedState is null ? Path : Path.Append(RemovedState);

    /// <summary>The next state forward, or null when the item is finished (last state or removed).</summary>
    public string? Next(string state)
    {
        var index = Path.IndexOf(state);
        return index >= 0 && index < Path.Length - 1 ? Path[index + 1] : null;
    }

    /// <summary>The states an item passes through to reach <paramref name="target"/>, after the first one.</summary>
    public IReadOnlyList<string> StepsTo(string target) =>
        target == RemovedState ? [target] : [.. Path.Skip(1).Take(Path.IndexOf(target))];
}
