using System.Text.Json;
using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Dtos;
using AdoPulse.Collector;
using AdoPulse.Data;
using Microsoft.Extensions.Caching.Memory;

namespace AdoPulse.Api.Access;

/// <summary>
/// Who has access (F-052), read live from Azure DevOps when an Admin asks and never stored: only Identities - Read
/// Identities and Teams are documented for Server 7.0. Answers are cached in memory for <see cref="CacheFor"/> per
/// connection (and its version, so an edit starts afresh), collection, and question.
/// </summary>
public sealed class AccessQueries(IAdoClientFactory clients, IMemoryCache cache, TimeProvider time)
{
    public static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);

    public const int MaxMatches = 20;
    public const int MaxLevels = 5;
    public const int MaxGroups = 500;
    public const int MaxPeopleCounted = 5000;

    /// <summary>The standard groups of a project, in the order shown, and the access each gives.</summary>
    public static readonly IReadOnlyList<(string Group, string Access)> StandardGroups =
    [
        ("Readers", "Reader"),
        ("Contributors", "Contributor"),
        ("Project Administrators", "Project Administrator"),
        ("Build Administrators", "Build Administrator"),
    ];

    private const string ValidUsers = "Project Valid Users";

    public Task<ProjectAccessResponse?> ProjectAsync(ConnectionProfile profile, string collection, string project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return CachedAsync(profile, collection, $"project:{project}", () => ReadProjectAsync(profile, collection, project, cancellationToken));
    }

    public Task<AccessProjectsResponse> ProjectsAsync(ConnectionProfile profile, string collection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return CachedAsync(profile, collection, "projects", async () =>
        {
            using var client = clients.Create(profile);
            var projects = new List<string>();
            await foreach (var project in client.GetProjectsAsync(collection, 200, cancellationToken))
            {
                if (!string.IsNullOrEmpty(project.Name))
                {
                    projects.Add(project.Name);
                }
            }
            return new AccessProjectsResponse(profile.Id, profile.Collections, collection, [.. projects.Order(StringComparer.OrdinalIgnoreCase)]);
        });
    }

    public Task<PersonAccessResponse> SearchAsync(ConnectionProfile profile, string collection, string search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return CachedAsync(profile, collection, $"search:{search}", async () =>
        {
            using var client = clients.Create(profile);
            var found = await client.ReadIdentitiesAsync(collection, IdentitySearch.General, search, IdentityMembership.None, cancellationToken);
            var matches = found.Where(identity => identity.Kind != IdentityKind.AzureDevOpsGroup).Take(MaxMatches)
                .Select(identity => new AccessMatch(identity.Id, Name(identity), identity.AccountName, Kind(identity))).ToList();
            return new PersonAccessResponse(profile.Id, collection, matches, null, time.GetUtcNow());
        })!;
    }

    public Task<PersonAccessResponse?> PersonAsync(ConnectionProfile profile, string collection, Guid id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return CachedAsync(profile, collection, $"person:{id:N}", () => ReadPersonAsync(profile, collection, id, cancellationToken));
    }

    private async Task<T> CachedAsync<T>(ConnectionProfile profile, string collection, string question, Func<Task<T>> read)
    {
        var key = $"access:{profile.Id:N}:{profile.Version:N}:{collection.ToUpperInvariant()}:{question.ToUpperInvariant()}";
        if (cache.TryGetValue(key, out T? cached))
        {
            return cached!;
        }
        var answer = await read();
        cache.Set(key, answer, CacheFor);
        return answer;
    }

    private async Task<ProjectAccessResponse?> ReadProjectAsync(ConnectionProfile profile, string collection, string project, CancellationToken cancellationToken)
    {
        using var client = clients.Create(profile);
        var groups = new List<(Identity Group, string Access, bool Custom)>();
        foreach (var (name, access) in StandardGroups)
        {
            if (await GroupAsync(client, collection, project, name, cancellationToken) is { } group)
            {
                groups.Add((group, access, false));
            }
        }
        var everyone = await GroupAsync(client, collection, project, ValidUsers, cancellationToken);
        if (groups.Count == 0 && everyone is null)
        {
            return null;
        }
        var teams = await client.GetTeamsAsync(collection, project, cancellationToken);
        var teamNames = teams.Select(team => $"[{project}]\\{team.Name}").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var known = groups.Select(group => group.Group.Descriptor).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (everyone is { Members.Count: > 0 })
        {
            foreach (var group in await client.ReadIdentitiesByDescriptorsAsync(collection, everyone.Members, IdentityMembership.Direct, cancellationToken))
            {
                if (group.Kind == IdentityKind.AzureDevOpsGroup && !known.Contains(group.Descriptor ?? "") && !teamNames.Contains(group.ProviderDisplayName ?? "")
                    && (group.ProviderDisplayName ?? "").StartsWith($"[{project}]\\", StringComparison.OrdinalIgnoreCase))
                {
                    groups.Add((group, "Custom", true));
                }
            }
        }

        var members = (await client.ReadIdentitiesByDescriptorsAsync(collection, [.. groups.SelectMany(group => group.Group.Members)], IdentityMembership.Direct, cancellationToken))
            .ToDictionary(identity => identity.Descriptor ?? "", StringComparer.OrdinalIgnoreCase);
        // AD groups open one level: their own direct members.
        var inside = (await client.ReadIdentitiesByDescriptorsAsync(collection,
                [.. members.Values.Where(member => member.Kind == IdentityKind.AdGroup).SelectMany(member => member.Members)], IdentityMembership.None, cancellationToken))
            .ToDictionary(identity => identity.Descriptor ?? "", StringComparer.OrdinalIgnoreCase);
        AccessMember Member(Identity member) => new(Name(member), member.AccountName, Kind(member),
            member.Kind == IdentityKind.AdGroup
                ? [.. member.Members.Select(descriptor => inside.GetValueOrDefault(descriptor)).OfType<Identity>()
                    .Select(child => new AccessMember(Name(child), child.AccountName, Kind(child), null)).OrderBy(child => child.Account, StringComparer.OrdinalIgnoreCase)]
                : null);
        var shown = new List<AccessGroup>();
        foreach (var (group, access, custom) in groups)
        {
            var read = await client.ReadIdentitiesByDescriptorsAsync(collection, [group.Descriptor!], IdentityMembership.ExpandedDown, cancellationToken);
            var expanded = read.Count > 0 ? read[0].Members : [];
            var counted = expanded.Take(MaxPeopleCounted).ToList();
            var people = (await client.ReadIdentitiesByDescriptorsAsync(collection, counted, IdentityMembership.None, cancellationToken))
                .Count(identity => identity.Kind == IdentityKind.User);
            shown.Add(new AccessGroup(ShortName(group, project), access, custom,
                [.. group.Members.Select(descriptor => members.GetValueOrDefault(descriptor)).OfType<Identity>()
                    .Select(Member)
                    .OrderBy(member => member.Kind).ThenBy(member => member.Name, StringComparer.OrdinalIgnoreCase)],
                people, expanded.Count > MaxPeopleCounted));
        }

        var teamList = new List<AccessTeam>();
        foreach (var team in teams)
        {
            var teamMembers = await client.GetTeamMembersAsync(collection, project, team.Id, cancellationToken);
            teamList.Add(new AccessTeam(team.Name ?? "", [.. teamMembers.Where(member => member.Identity is not null)
                .Select(member => new AccessTeamMember(member.Identity!.DisplayName ?? "", member.Identity.UniqueName ?? "", member.IsTeamAdmin))]));
        }
        return new ProjectAccessResponse(profile.Id, collection, project, shown, teamList, everyone is { Members.Count: > 0 }, time.GetUtcNow());
    }

    private async Task<PersonAccessResponse?> ReadPersonAsync(ConnectionProfile profile, string collection, Guid id, CancellationToken cancellationToken)
    {
        using var client = clients.Create(profile);
        var found = await client.ReadIdentitiesByIdsAsync(collection, [id], IdentityMembership.Direct, cancellationToken);
        if (found.Count == 0)
        {
            return null;
        }
        var start = found[0];
        var projects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await foreach (var project in client.GetProjectsAsync(collection, 200, cancellationToken))
        {
            if (!string.IsNullOrEmpty(project.Name))
            {
                projects.Add(project.Name);
            }
        }

        // Walk up the direct memberships, level by level, remembering the shortest path to each group.
        var paths = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var frontier = new List<(Identity Identity, List<string> Path)> { (start, []) };
        var reaches = new List<ProjectReach>();
        var truncated = false;
        for (var level = 0; level < MaxLevels && frontier.Count > 0; level++)
        {
            var parents = frontier.SelectMany(item => item.Identity.MemberOf.Select(parent => (Parent: parent, item.Path, Child: item.Identity))).ToList();
            var fresh = parents.Where(parent => !paths.ContainsKey(parent.Parent)).ToList();
            if (paths.Count + fresh.Select(parent => parent.Parent).Distinct(StringComparer.OrdinalIgnoreCase).Count() > MaxGroups)
            {
                truncated = true;
                break;
            }
            foreach (var (parent, path, child) in fresh)
            {
                // The path to a parent runs through the child, unless the child is where we started.
                paths.TryAdd(parent, level == 0 ? [] : [.. path, Name(child)]);
            }
            var read = await client.ReadIdentitiesByDescriptorsAsync(collection, [.. fresh.Select(parent => parent.Parent).Distinct(StringComparer.OrdinalIgnoreCase)],
                IdentityMembership.Direct, cancellationToken);
            frontier = [];
            foreach (var group in read)
            {
                var path = paths[group.Descriptor ?? ""];
                frontier.Add((group, path));
                if (group.Kind == IdentityKind.AzureDevOpsGroup && Scope(group) is { } scope && projects.Contains(scope))
                {
                    var name = ShortName(group, scope);
                    if (!name.Equals(ValidUsers, StringComparison.OrdinalIgnoreCase))
                    {
                        reaches.Add(new ProjectReach(scope, name, AccessOf(name, scope), path));
                    }
                }
            }
            if (level == MaxLevels - 1 && frontier.Any(item => item.Identity.MemberOf.Any(parent => !paths.ContainsKey(parent))))
            {
                truncated = true;
            }
        }
        var ordered = reaches
            .OrderBy(reach => reach.Project, StringComparer.OrdinalIgnoreCase)
            .ThenBy(reach => Rank(reach.Access)).ThenBy(reach => reach.Path.Count).ThenBy(reach => reach.Group, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new PersonAccessResponse(profile.Id, collection, [],
            new PersonAccess(start.Id, Name(start), start.AccountName, Kind(start), ordered, truncated), time.GetUtcNow());
    }

    private static async Task<Identity?> GroupAsync(AdoClient client, string collection, string project, string name, CancellationToken cancellationToken) =>
        (await client.ReadIdentitiesAsync(collection, IdentitySearch.LocalGroupName, $"[{project}]\\{name}", IdentityMembership.Direct, cancellationToken))
            .FirstOrDefault(group => string.Equals(group.ProviderDisplayName, $"[{project}]\\{name}", StringComparison.OrdinalIgnoreCase));

    /// <summary>The access a project group gives: a standard group's, a team's, or Custom.</summary>
    private static string AccessOf(string group, string project)
    {
        foreach (var (name, access) in StandardGroups)
        {
            if (name.Equals(group, StringComparison.OrdinalIgnoreCase))
            {
                return access;
            }
        }
        return group.Equals($"{project} Team", StringComparison.OrdinalIgnoreCase) || group.EndsWith(" Team", StringComparison.OrdinalIgnoreCase) ? "Team member" : "Custom";
    }

    private static int Rank(string access) => access switch
    {
        "Project Administrator" => 0,
        "Build Administrator" => 1,
        "Contributor" => 2,
        "Reader" => 3,
        "Team member" => 4,
        _ => 5,
    };

    /// <summary>The scope of an Azure DevOps group: the part in brackets of [Scope]\Name.</summary>
    private static string? Scope(Identity group)
    {
        var name = group.ProviderDisplayName ?? "";
        var end = name.IndexOf("]\\", StringComparison.Ordinal);
        return name.StartsWith('[') && end > 1 ? name[1..end] : group.Property("ScopeName");
    }

    private static string ShortName(Identity group, string project)
    {
        var name = group.ProviderDisplayName ?? "";
        var prefix = $"[{project}]\\";
        return name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? name[prefix.Length..] : name;
    }

    private static string Name(Identity identity) => identity.ProviderDisplayName ?? identity.AccountName;

    private static string Kind(Identity identity) => JsonNamingPolicy.CamelCase.ConvertName(identity.Kind.ToString());
}
