namespace AdoPulse.Api.Connections;

/// <summary>What every signed-in user may see about a profile: enough for the connection selector.</summary>
public sealed record ConnectionSummary(Guid Id, string Name);
