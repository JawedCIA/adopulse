using System.Globalization;
using AdoPulse.MockAdo.Protocol;
using AdoPulse.MockAdo.Rest;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Routes;

/// <summary>Identities - Read Identities and Teams - Get Teams and Get Team Members (F-052, api-version 7.0).</summary>
public static class IdentityRoutes
{
    private static readonly string[] _filters = ["AccountName", "DisplayName", "MailAddress", "General", "LocalGroupName"];
    private static readonly string[] _memberships = ["None", "Direct", "Expanded", "ExpandedUp", "ExpandedDown"];

    public static RouteGroupBuilder MapIdentityRoutes(this RouteGroupBuilder collectionApis)
    {
        ArgumentNullException.ThrowIfNull(collectionApis);

        collectionApis.MapGet("/identities", (string collection, HttpContext context, SimulationEngine engine) => Read(context, collection, engine));

        collectionApis.MapGet("/projects/{projectId}/teams", (string collection, string projectId, HttpContext context, SimulationEngine engine) =>
        {
            var target = DistributedTaskRoutes.Collection(engine, collection);
            var project = target.Projects.FirstOrDefault(candidate => Matches(candidate, projectId));
            if (project is null)
            {
                return AdoErrors.ProjectNotFound(projectId);
            }
            var baseUrl = BaseUrl(context);
            var teams = IdentityCatalog.For(target)
                .Where(node => node.ScopeName == project.Name && node.DisplayName == $"[{project.Name}]\\{project.Name} Team")
                .Select(node => new WebApiTeam(node.Id, node.Account, $"{baseUrl}/{Uri.EscapeDataString(collection)}/_apis/projects/{project.Id}/teams/{node.Id}",
                    node.Description ?? "", MockIdentity.Url(baseUrl, collection, node.Id), project.Id, project.Name))
                .ToList();
            return Results.Json(new ListEnvelope<WebApiTeam>(teams.Count, teams));
        });

        collectionApis.MapGet("/projects/{projectId}/teams/{teamId}/members", (string collection, string projectId, string teamId, HttpContext context, SimulationEngine engine) =>
        {
            var target = DistributedTaskRoutes.Collection(engine, collection);
            var project = target.Projects.FirstOrDefault(candidate => Matches(candidate, projectId));
            if (project is null)
            {
                return AdoErrors.ProjectNotFound(projectId);
            }
            var nodes = IdentityCatalog.For(target);
            var team = nodes.FirstOrDefault(node => node.ScopeName == project.Name && node.DisplayName == $"[{project.Name}]\\{project.Name} Team"
                && (node.Id.ToString().Equals(teamId, StringComparison.OrdinalIgnoreCase) || node.Account.Equals(teamId, StringComparison.OrdinalIgnoreCase)));
            if (team is null)
            {
                return AdoErrors.TeamNotFound(teamId);
            }
            var baseUrl = BaseUrl(context);
            var members = team.Members.Select((id, index) => nodes.First(node => node.Id == id)).Select((member, index) =>
                new TeamMember(new IdentityRef(member.Id.ToString(), member.DisplayName, $"{IdentityCatalog.Domain}\\{member.Account}",
                    MockIdentity.Url(baseUrl, collection, member.Id)), IsTeamAdmin: index == 0)).ToList();
            return Results.Json(new ListEnvelope<TeamMember>(members.Count, members));
        });

        return collectionApis;
    }

    private static IResult Read(HttpContext context, string collection, SimulationEngine engine)
    {
        var query = context.Request.Query;
        var filter = query["searchFilter"].ToString();
        var value = query["filterValue"].ToString();
        var descriptors = query["descriptors"].ToString();
        var ids = query["identityIds"].ToString();
        var membershipText = query["queryMembership"].ToString() is { Length: > 0 } text ? text : "None";
        var membership = _memberships.FirstOrDefault(known => known.Equals(membershipText, StringComparison.OrdinalIgnoreCase));
        if (membership is null)
        {
            return AdoErrors.InvalidParameter($"The value '{membershipText}' for queryMembership is not valid.");
        }
        var nodes = IdentityCatalog.For(DistributedTaskRoutes.Collection(engine, collection));
        IEnumerable<MockIdentityNode> found;
        if (filter.Length > 0)
        {
            var known = _filters.FirstOrDefault(candidate => candidate.Equals(filter, StringComparison.OrdinalIgnoreCase));
            if (known is null || value.Length == 0)
            {
                return AdoErrors.InvalidParameter("searchFilter must be AccountName, DisplayName, MailAddress, General, or LocalGroupName, with a filterValue.");
            }
            found = nodes.Where(node => Search(node, known, value));
        }
        else if (descriptors.Length > 0)
        {
            found = descriptors.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(descriptor => nodes.FirstOrDefault(node => node.Descriptor.Equals(descriptor.Trim(), StringComparison.OrdinalIgnoreCase)))
                .OfType<MockIdentityNode>();
        }
        else if (ids.Length > 0)
        {
            var parsed = new List<Guid>();
            foreach (var id in ids.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!Guid.TryParse(id.Trim(), out var guid))
                {
                    return AdoErrors.InvalidParameter($"The value '{id}' for identityIds is not valid.");
                }
                parsed.Add(guid);
            }
            found = parsed.Select(id => nodes.FirstOrDefault(node => node.Id == id)).OfType<MockIdentityNode>();
        }
        else
        {
            return AdoErrors.InvalidParameter("Give searchFilter and filterValue, descriptors, or identityIds.");
        }
        var identities = found.Select(node => Map(node, nodes, membership)).ToList();
        return Results.Json(new ListEnvelope<Identity>(identities.Count, identities));
    }

    private static bool Search(MockIdentityNode node, string filter, string value) => filter switch
    {
        "AccountName" => node.Kind != MockIdentityNode.TeamFoundationGroup
            && $"{node.Domain}\\{node.Account}".Equals(value, StringComparison.OrdinalIgnoreCase),
        "DisplayName" => node.DisplayName.Contains(value, StringComparison.OrdinalIgnoreCase),
        "MailAddress" => node.Mail?.Equals(value, StringComparison.OrdinalIgnoreCase) == true,
        "LocalGroupName" => node.Kind == MockIdentityNode.TeamFoundationGroup
            && (node.DisplayName.Equals(value, StringComparison.OrdinalIgnoreCase) || node.Account.Equals(value, StringComparison.OrdinalIgnoreCase)),
        _ => node.DisplayName.Contains(value, StringComparison.OrdinalIgnoreCase)
            || (node.Kind != MockIdentityNode.TeamFoundationGroup && $"{node.Domain}\\{node.Account}".Contains(value, StringComparison.OrdinalIgnoreCase)),
    };

    private static Identity Map(MockIdentityNode node, IReadOnlyList<MockIdentityNode> nodes, string membership)
    {
        var down = membership switch
        {
            "Direct" => node.Members.ToList(),
            "Expanded" or "ExpandedDown" => Descendants(node, nodes),
            _ => [],
        };
        var up = membership switch
        {
            "Direct" => [.. nodes.Where(parent => parent.Members.Contains(node.Id)).Select(parent => parent.Id)],
            "Expanded" or "ExpandedUp" => Ancestors(node, nodes),
            _ => new List<Guid>(),
        };
        string DescriptorOf(Guid id) => nodes.First(candidate => candidate.Id == id).Descriptor;
        var properties = new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
        {
            ["SchemaClassName"] = Text(node.IsContainer ? "Group" : "User"),
            ["Description"] = Text(node.Description ?? ""),
            ["Domain"] = Text(node.Domain),
            ["Account"] = Text(node.Account),
            ["SpecialType"] = Text(node.SpecialType),
        };
        if (node.Mail is not null)
        {
            properties["Mail"] = Text(node.Mail);
        }
        if (node.ScopeName is not null)
        {
            properties["ScopeName"] = Text(node.ScopeName);
            properties["SecurityGroup"] = Text("SecurityGroup");
        }
        return new Identity(node.Id, node.Descriptor, node.SubjectDescriptor, node.DisplayName, IsActive: true,
            node.IsContainer ? true : null, [.. down.Select(DescriptorOf)], [.. up.Select(DescriptorOf)],
            [.. down.Select(id => id.ToString("N"))], properties, ResourceVersion: 2, MetaTypeId: node.IsContainer ? 255 : 0);
    }

    private static List<Guid> Descendants(MockIdentityNode node, IReadOnlyList<MockIdentityNode> nodes)
    {
        var seen = new List<Guid>();
        var queue = new Queue<Guid>(node.Members);
        while (queue.TryDequeue(out var id))
        {
            if (seen.Contains(id))
            {
                continue;
            }
            seen.Add(id);
            foreach (var child in nodes.First(candidate => candidate.Id == id).Members)
            {
                queue.Enqueue(child);
            }
        }
        return seen;
    }

    private static List<Guid> Ancestors(MockIdentityNode node, IReadOnlyList<MockIdentityNode> nodes)
    {
        var seen = new List<Guid>();
        var queue = new Queue<Guid>([node.Id]);
        while (queue.TryDequeue(out var id))
        {
            foreach (var parent in nodes.Where(candidate => candidate.Members.Contains(id)))
            {
                if (!seen.Contains(parent.Id))
                {
                    seen.Add(parent.Id);
                    queue.Enqueue(parent.Id);
                }
            }
        }
        return seen;
    }

    private static PropertyValue Text(string value) => new("System.String", value);

    private static bool Matches(ProjectState project, string key) =>
        project.Id.ToString().Equals(key, StringComparison.OrdinalIgnoreCase) || project.Name.Equals(key, StringComparison.OrdinalIgnoreCase);

    private static string BaseUrl(HttpContext context) => $"{context.Request.Scheme}://{context.Request.Host}{context.Request.PathBase}";
}
