namespace AdoPulse.Api.Access;

/// <summary>
/// A member of a group: its name, account, and kind (user, azureDevOpsGroup, or adGroup). An AD group also lists its
/// own direct members, one level down; for anything else <see cref="Members"/> is null.
/// </summary>
public sealed record AccessMember(string Name, string Account, string Kind, IReadOnlyList<AccessMember>? Members);

/// <summary>
/// One of the project's groups: its name, the access it gives (Reader, Contributor, Project Administrator, Build
/// Administrator, or Custom), whether it is a custom group, its direct members, and how many people it holds when
/// expanded through nested and AD groups (<see cref="PeopleCapped"/> when the count stopped at the cap).
/// </summary>
public sealed record AccessGroup(string Name, string Access, bool Custom, IReadOnlyList<AccessMember> Members, int People, bool PeopleCapped);

public sealed record AccessTeamMember(string Name, string Account, bool IsTeamAdmin);

public sealed record AccessTeam(string Name, IReadOnlyList<AccessTeamMember> Members);

/// <summary>
/// GET /api/admin/access/project (F-052): read live from Azure DevOps when asked (or from the 5-minute cache, as of
/// <see cref="ReadAt"/>). <see cref="CustomGroupsListed"/> is false when the project's Project Valid Users group did not
/// list its members, so custom groups could not be found.
/// </summary>
public sealed record ProjectAccessResponse(
    Guid ConnectionId, string Collection, string Project, IReadOnlyList<AccessGroup> Groups, IReadOnlyList<AccessTeam> Teams,
    bool CustomGroupsListed, DateTimeOffset ReadAt);

/// <summary>GET /api/admin/access/projects (F-052): the connection's collections, and the projects of the chosen one, for the pickers.</summary>
public sealed record AccessProjectsResponse(Guid ConnectionId, IReadOnlyList<string> Collections, string Collection, IReadOnlyList<string> Projects);

/// <summary>A person or AD group a search found.</summary>
public sealed record AccessMatch(Guid Id, string Name, string Account, string Kind);

/// <summary>
/// One way a person or group reaches a project: the group that gives the access, its kind (Reader, Contributor,
/// Project Administrator, Build Administrator, Team member, or Custom), and the groups in between, nearest first.
/// </summary>
public sealed record ProjectReach(string Project, string Group, string Access, IReadOnlyList<string> Path);

/// <summary>
/// A person or AD group's access: every project it reaches. <see cref="Truncated"/> when the walk up the memberships
/// stopped at its limits (5 levels, 500 groups).
/// </summary>
public sealed record PersonAccess(Guid Id, string Name, string Account, string Kind, IReadOnlyList<ProjectReach> Projects, bool Truncated);

/// <summary>GET /api/admin/access/person (F-052): the matches of a search, or one identity's access.</summary>
public sealed record PersonAccessResponse(Guid ConnectionId, string Collection, IReadOnlyList<AccessMatch> Matches, PersonAccess? Access, DateTimeOffset ReadAt);
