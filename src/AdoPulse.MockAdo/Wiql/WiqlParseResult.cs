namespace AdoPulse.MockAdo.Wiql;

/// <summary>Either a parsed <see cref="Query"/> or an <see cref="Error"/> message for a 400 response.</summary>
public sealed record WiqlParseResult(WiqlQuery? Query, string? Error);
