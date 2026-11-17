namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// The simulated work item types: the Agile process (Microsoft Learn, "Agile workflow in Azure Boards" and
/// "How workflow category states are used"). States are only those Learn names for each type: Bug, Epic,
/// Feature, and User Story are Active and Closed (category table), User Story also Resolved (workflow text),
/// Bug Resolved, Epic/Feature/User Story Removed, Test Case Design, Ready, and Closed. Task's Closed and
/// Removed come from the Query By Wiql sample; Task's Active is shown only in a diagram (open question).
/// Weights are the mock's choice, aiming for a realistic backlog: most old work is closed.
/// </summary>
public static class WorkItemProcess
{
    public static IReadOnlyList<WorkItemType> Types { get; } =
    [
        new("Task", 35, ["New", "Active", "Closed"], "Removed",
            [("New", 20), ("Active", 20), ("Closed", 55), ("Removed", 5)]),
        new("Bug", 20, ["New", "Active", "Resolved", "Closed"], null,
            [("New", 15), ("Active", 20), ("Resolved", 10), ("Closed", 55)]),
        new("User Story", 20, ["New", "Active", "Resolved", "Closed"], "Removed",
            [("New", 20), ("Active", 20), ("Resolved", 8), ("Closed", 47), ("Removed", 5)]),
        new("Test Case", 12, ["Design", "Ready", "Closed"], null,
            [("Design", 20), ("Ready", 60), ("Closed", 20)]),
        new("Feature", 8, ["New", "Active", "Closed"], "Removed",
            [("New", 25), ("Active", 30), ("Closed", 40), ("Removed", 5)]),
        new("Epic", 5, ["New", "Active", "Closed"], "Removed",
            [("New", 30), ("Active", 35), ("Closed", 30), ("Removed", 5)]),
    ];

    public static WorkItemType Find(string name) => Types.First(type => type.Name == name);

    public static WorkItemType PickType(SimulationRandom random) =>
        Pick(Types, type => type.Mix, random);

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
