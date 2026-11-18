namespace AdoPulse.MockAdo.Simulation;

public sealed record WorkItemScenario
{
    /// <summary>Work items generated in the past when the scenario loads.</summary>
    public required int Count { get; init; }

    /// <summary>Share of seeded work items with attachments, and of simulated changes that add one.</summary>
    public required double AttachmentRate { get; init; }

    /// <summary>New work items per hour while the simulation runs (F-014). Default 6.</summary>
    public double CreatedPerHour { get; init; } = 6;

    /// <summary>Changes per hour to existing work items: a state change or an added attachment (F-014). Default 30.</summary>
    public double ChangesPerHour { get; init; } = 30;

    /// <summary>
    /// Project name to process name (F-040): "agile" (the default for every project not listed) or
    /// "scrumCustom" (Scrum with a custom type and state).
    /// </summary>
    public IReadOnlyDictionary<string, string> Processes { get; init; } = new Dictionary<string, string>();
}
