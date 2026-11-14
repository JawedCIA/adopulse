namespace AdoPulse.MockAdo.Simulation;

/// <summary>A build definition. Its jobs run in <see cref="PoolId"/>. The build API arrives in F-013.</summary>
public sealed record DefinitionState(int Id, string Name, Guid ProjectId, int PoolId);
