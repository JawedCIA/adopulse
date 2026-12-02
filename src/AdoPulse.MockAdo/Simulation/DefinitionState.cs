namespace AdoPulse.MockAdo.Simulation;

/// <summary>A build definition. Its jobs run in <see cref="PoolId"/>, one of the server's pools (F-081).</summary>
public sealed record DefinitionState(int Id, string Name, Guid ProjectId, int PoolId);
