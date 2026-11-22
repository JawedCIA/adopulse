using System.Globalization;
using System.Text;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>One identity of the mock (F-052): a person, an AD group, or an Azure DevOps group, and its direct members.</summary>
public sealed record MockIdentityNode(
    Guid Id, string Descriptor, string SubjectDescriptor, string DisplayName, string Kind, string Account, string Domain,
    string? ScopeName, string? Description, string SpecialType, string? Mail, IReadOnlyList<Guid> Members)
{
    public const string User = "user";
    public const string AdGroup = "adGroup";
    public const string TeamFoundationGroup = "teamFoundationGroup";

    public bool IsContainer => Kind != User;
}

/// <summary>
/// Who belongs where (F-052), built from a collection's projects and the mock's people, never stored. The mock's 12
/// users and three AD groups (MOCK\App-Devs holding users 1 to 6 and MOCK\Leads, MOCK\Ops holding users 7 to 9, and
/// MOCK\Leads holding users 10 to 12); per project, the standard groups ([P]\Readers, Contributors, Project
/// Administrators, Build Administrators, Project Valid Users) and a team group ([P]\P Team, two users); a custom
/// [P]\Release Approvers group in the first project; and two collection groups. Contributors hold App-Devs and the
/// team; Readers hold Ops; Project Administrators hold user 10 (and Leads, in the first project); Build Administrators
/// hold user 11; Project Valid Users hold every group of the project. AD identities use a placeholder descriptor
/// (Learn shows none; an open question).
/// </summary>
public static class IdentityCatalog
{
    public const string TeamFoundationType = "Microsoft.TeamFoundation.Identity";

    /// <summary>A placeholder: Learn's samples show no AD (Windows) identity (open question in docs/MOCK-ADO.md).</summary>
    public const string WindowsType = "System.Security.Principal.WindowsIdentity";

    public const string Domain = "MOCK";

    public static IReadOnlyList<MockIdentityNode> For(CollectionState collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        var nodes = new List<MockIdentityNode>();
        var users = Enumerable.Range(1, WorkItemFactory.UserCount).Select(n =>
        {
            var account = $"user{n:00}";
            return Windows(MockIdentity.Id(n), 1000 + n, MockIdentity.DisplayName(n), MockIdentityNode.User, account, "", $"{account}@mock.example", []);
        }).ToList();
        nodes.AddRange(users);
        Guid UserId(int n) => users[n - 1].Id;

        var leads = Windows(Guid(collection.Name, "ad-leads"), 2003, @"MOCK\Leads", MockIdentityNode.AdGroup, "Leads", "Team leads", null,
            [UserId(10), UserId(11), UserId(12)]);
        var ops = Windows(Guid(collection.Name, "ad-ops"), 2002, @"MOCK\Ops", MockIdentityNode.AdGroup, "Ops", "Operations", null,
            [UserId(7), UserId(8), UserId(9)]);
        var devs = Windows(Guid(collection.Name, "ad-devs"), 2001, @"MOCK\App-Devs", MockIdentityNode.AdGroup, "App-Devs", "Application developers", null,
            [.. Enumerable.Range(1, 6).Select(UserId), leads.Id]);
        nodes.AddRange([devs, ops, leads]);

        var sequence = 0;
        MockIdentityNode Group(string scope, string name, string description, IReadOnlyList<Guid> members, string special = "Generic")
        {
            sequence++;
            var sid = string.Create(CultureInfo.InvariantCulture, $"S-1-9-1551374245-{StableNumber(collection.Name)}-{StableNumber(scope)}-{sequence}");
            return new MockIdentityNode(Guid(collection.Name, $"{scope}/{name}"), $"{TeamFoundationType};{sid}",
                $"vssgp.{Convert.ToBase64String(Encoding.UTF8.GetBytes(sid)).TrimEnd('=')}", $"[{scope}]\\{name}", MockIdentityNode.TeamFoundationGroup,
                name, $"vstfs:///Classification/TeamProject/{scope}", scope, description, special, null, members);
        }

        for (var index = 0; index < collection.Projects.Length; index++)
        {
            var project = collection.Projects[index].Name;
            var first = index == 0;
            var team = Group(project, $"{project} Team", "The default project team.",
                [UserId(1 + (index % WorkItemFactory.UserCount)), UserId(1 + ((index + 1) % WorkItemFactory.UserCount))]);
            var groups = new List<MockIdentityNode>
            {
                Group(project, "Readers", "Members of this group have access to the team project.", [ops.Id]),
                Group(project, "Contributors", "Members of this group can add, modify, and delete items within the team project.", [devs.Id, team.Id]),
                Group(project, "Project Administrators", "Members of this group can perform all operations in the team project.",
                    first ? [UserId(10), leads.Id] : [UserId(10)]),
                Group(project, "Build Administrators", "Members of this group can create, modify and delete build definitions and manage queued and completed builds.", [UserId(11)]),
                team,
            };
            if (first)
            {
                groups.Add(Group(project, "Release Approvers", "A custom group.", [UserId(5)]));
            }
            groups.Add(Group(project, "Project Valid Users", "This application group contains all users and groups that have access to the team project.",
                [.. groups.Select(group => group.Id)], "EveryoneApplicationGroup"));
            nodes.AddRange(groups);
        }
        nodes.Add(Group(collection.Name, "Project Collection Administrators", "Members of this application group can perform all privileged operations on the Team Project Collection.", [UserId(12)]));
        nodes.Add(Group(collection.Name, "Project Collection Valid Users", "This application group contains all users and groups that have access to the Team Project Collection.",
            [.. nodes.Where(node => node.Kind == MockIdentityNode.TeamFoundationGroup && node.ScopeName != collection.Name).Select(node => node.Id)], "EveryoneApplicationGroup"));
        return nodes;
    }

    private static MockIdentityNode Windows(Guid id, int rid, string displayName, string kind, string account, string description, string? mail, IReadOnlyList<Guid> members)
    {
        var sid = string.Create(CultureInfo.InvariantCulture, $"S-1-5-21-1000-1000-1000-{rid}");
        return new MockIdentityNode(id, $"{WindowsType};{sid}", $"win.{Convert.ToBase64String(Encoding.UTF8.GetBytes(sid)).TrimEnd('=')}",
            displayName, kind, account, Domain, null, description, "Generic", mail, members);
    }

    private static Guid Guid(string collection, string key)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes($"identity/{collection}/{key}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    private static long StableNumber(string text) =>
        BitConverter.ToUInt32(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text.ToUpperInvariant())), 0);
}
