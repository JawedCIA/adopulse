namespace AdoPulse.MockAdo.Simulation;

public sealed record WorkItemScenario
{
    public required int Count { get; init; }

    public required double AttachmentRate { get; init; }
}
