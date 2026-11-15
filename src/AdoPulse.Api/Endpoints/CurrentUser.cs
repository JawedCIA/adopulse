namespace AdoPulse.Api.Endpoints;

/// <summary>
/// Response of GET /api/me. Roles are listed lowest first. MustChangePassword and CanSignOut apply
/// to local accounts; in other modes both are false.
/// </summary>
public sealed record CurrentUser(string Name, IReadOnlyList<string> Roles, bool MustChangePassword, bool CanSignOut);
