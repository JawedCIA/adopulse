namespace AdoPulse.Api.Endpoints;

/// <summary>Response of GET /api/me. Roles are listed lowest first.</summary>
public sealed record CurrentUser(string Name, IReadOnlyList<string> Roles);
