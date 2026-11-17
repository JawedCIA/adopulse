namespace AdoPulse.MockAdo.Simulation;

/// <summary>A fake person who changes work items, for <c>revisedBy</c>. Names are obviously fake.</summary>
public sealed record WorkItemUser(Guid Id, string DisplayName, string UniqueName);
