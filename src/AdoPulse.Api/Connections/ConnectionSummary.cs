namespace AdoPulse.Api.Connections;

/// <summary>
/// What every signed-in user may see about a profile: enough for the connection selector, and its collection names
/// for each page's Collection filter (F-077). Never the URL, the auth mode, or anything secret.
/// </summary>
public sealed record ConnectionSummary(Guid Id, string Name, IReadOnlyList<string> Collections);
