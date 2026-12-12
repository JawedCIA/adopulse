namespace AdoPulse.Api.Endpoints;

/// <summary>
/// Response of GET /api/me. Roles are listed lowest first. MustChangePassword and CanSignOut apply
/// to local accounts; in other modes both are false. Demo is true when Demo:Enabled is set (F-075): the data comes from
/// the simulated Azure DevOps server of the Docker demo, and the web app says so on every page.
/// </summary>
public sealed record CurrentUser(string Name, IReadOnlyList<string> Roles, bool MustChangePassword, bool CanSignOut, bool Demo);
