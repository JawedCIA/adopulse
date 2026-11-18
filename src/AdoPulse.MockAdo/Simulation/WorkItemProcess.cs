using System.Collections.Immutable;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// The simulated processes (F-014, F-040). Every project uses <see cref="Agile"/> unless its collection's
/// work item settings name another process for it.
///
/// Agile (Microsoft Learn, "Agile workflow in Azure Boards" and "How workflow category states are used"):
/// states are only those Learn names for each type: Bug, Epic, Feature, and User Story are Active and Closed
/// (category table), User Story also Resolved (workflow text), Bug Resolved, Epic/Feature/User Story Removed,
/// Test Case Design, Ready, and Closed. Task's Closed and Removed come from the Query By Wiql sample; Task's
/// Active is shown only in a diagram (kept by decision, 2026-11-17).
///
/// Scrum with a custom type (<see cref="ScrumCustom"/>): the Scrum states Learn's category table lists (New and
/// Committed for Bug, Epic, Feature, and Product Backlog Item; To Do for Task; Done; Removed; and the shared
/// test states Design, Ready, Closed for Test Case), plus a custom "Change Request" type with a custom "Ready for
/// QA" state, the kind of customization Learn's states sample shows ("CustomState" in InProgress). Learn's
/// category table does not say which Scrum types have Removed; the mock gives it to Product Backlog Item, Feature,
/// and Epic, as Agile does to its requirement and portfolio types.
///
/// Categories are from the same Learn page. Weights, colors, and reference names of the custom type are the
/// mock's choice, aiming for a realistic backlog: most old work is finished.
/// </summary>
public static class WorkItemProcess
{
    public const string AgileName = "agile";
    public const string ScrumCustomName = "scrumCustom";

    public static IReadOnlyList<string> Names { get; } = [AgileName, ScrumCustomName];

    // Declared before the type lists: static values are set in file order, and the lists use this table.
    // State categories from Learn's category table; "Ready for QA" is the custom state, placed in InProgress.
    private static readonly Dictionary<string, string> _categories = new(StringComparer.Ordinal)
    {
        ["New"] = "Proposed",
        ["To Do"] = "Proposed",
        ["Design"] = "Proposed",
        ["Active"] = "InProgress",
        ["Committed"] = "InProgress",
        ["Ready"] = "InProgress",
        ["Ready for QA"] = "InProgress",
        ["Resolved"] = "Resolved",
        ["Closed"] = "Completed",
        ["Done"] = "Completed",
        ["Removed"] = "Removed",
    };

    public static IReadOnlyList<WorkItemType> Agile { get; } =
    [
        Type("Task", 35, ["New", "Active", "Closed"], "Removed",
            [("New", 20), ("Active", 20), ("Closed", 55), ("Removed", 5)], "F2CB1D"),
        Type("Bug", 20, ["New", "Active", "Resolved", "Closed"], null,
            [("New", 15), ("Active", 20), ("Resolved", 10), ("Closed", 55)], "CC293D"),
        Type("User Story", 20, ["New", "Active", "Resolved", "Closed"], "Removed",
            [("New", 20), ("Active", 20), ("Resolved", 8), ("Closed", 47), ("Removed", 5)], "009CCC"),
        Type("Test Case", 12, ["Design", "Ready", "Closed"], null,
            [("Design", 20), ("Ready", 60), ("Closed", 20)], "004B50"),
        Type("Feature", 8, ["New", "Active", "Closed"], "Removed",
            [("New", 25), ("Active", 30), ("Closed", 40), ("Removed", 5)], "773B93"),
        Type("Epic", 5, ["New", "Active", "Closed"], "Removed",
            [("New", 30), ("Active", 35), ("Closed", 30), ("Removed", 5)], "FF7B00"),
    ];

    public static IReadOnlyList<WorkItemType> ScrumCustom { get; } =
    [
        Type("Task", 30, ["To Do", "Done"], null,
            [("To Do", 35), ("Done", 65)], "F2CB1D"),
        Type("Product Backlog Item", 22, ["New", "Committed", "Done"], "Removed",
            [("New", 20), ("Committed", 20), ("Done", 55), ("Removed", 5)], "009CCC"),
        Type("Bug", 18, ["New", "Committed", "Done"], null,
            [("New", 20), ("Committed", 25), ("Done", 55)], "CC293D"),
        Type("Change Request", 10, ["New", "Ready for QA", "Done"], null,
            [("New", 25), ("Ready for QA", 25), ("Done", 50)], "5688E0", referenceName: "Custom.ChangeRequest"),
        Type("Test Case", 10, ["Design", "Ready", "Closed"], null,
            [("Design", 20), ("Ready", 60), ("Closed", 20)], "004B50"),
        Type("Feature", 6, ["New", "Committed", "Done"], "Removed",
            [("New", 25), ("Committed", 30), ("Done", 40), ("Removed", 5)], "773B93"),
        Type("Epic", 4, ["New", "Committed", "Done"], "Removed",
            [("New", 30), ("Committed", 35), ("Done", 30), ("Removed", 5)], "FF7B00"),
    ];

    /// <summary>The Agile types (the default process); kept for callers that predate processes.</summary>
    public static IReadOnlyList<WorkItemType> Types => Agile;

    private static WorkItemType Type(
        string name, int mix, string[] path, string? removed, (string, int)[] distribution, string color, string? referenceName = null)
    {
        var states = removed is null ? path : [.. path, removed];
        return new WorkItemType(name, mix, [.. path], removed, [.. distribution])
        {
            Categories = states.ToImmutableDictionary(state => state, state => _categories[state], StringComparer.Ordinal),
            ReferenceName = referenceName ?? $"Microsoft.VSTS.WorkItemTypes.{name.Replace(" ", "", StringComparison.Ordinal)}",
            Color = color,
        };
    }

    /// <summary>The process a project uses: the one its collection's settings name, otherwise Agile.</summary>
    public static IReadOnlyList<WorkItemType> For(WorkItemScenario settings, string projectName)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.Processes.TryGetValue(projectName, out var name) && name == ScrumCustomName ? ScrumCustom : Agile;
    }

    /// <summary>An Agile type by name.</summary>
    public static WorkItemType Find(string name) => Find(Agile, name);

    public static WorkItemType Find(IReadOnlyList<WorkItemType> process, string name) => process.First(type => type.Name == name);

    /// <summary>A type by name in either process, ignoring case (routes look types up this way); null when none.</summary>
    public static WorkItemType? Lookup(IReadOnlyList<WorkItemType> process, string name) =>
        process.FirstOrDefault(type => string.Equals(type.Name, name, StringComparison.OrdinalIgnoreCase));

    public static WorkItemType PickType(SimulationRandom random) => PickType(Agile, random);

    public static WorkItemType PickType(IReadOnlyList<WorkItemType> process, SimulationRandom random) =>
        Pick(process, type => type.Mix, random);

    public static string PickState(WorkItemType type, SimulationRandom random)
    {
        ArgumentNullException.ThrowIfNull(type);
        return Pick(type.Distribution, entry => entry.Weight, random).State;
    }

    internal static T Pick<T>(IReadOnlyList<T> items, Func<T, int> weight, SimulationRandom random)
    {
        var ticket = random.Next(items.Sum(weight));
        foreach (var item in items)
        {
            ticket -= weight(item);
            if (ticket < 0)
            {
                return item;
            }
        }
        return items[^1];
    }
}
