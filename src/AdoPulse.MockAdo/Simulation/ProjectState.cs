namespace AdoPulse.MockAdo.Simulation;

public sealed record ProjectState(Guid Id, string Name, DateTimeOffset CreatedOn, long Revision);
