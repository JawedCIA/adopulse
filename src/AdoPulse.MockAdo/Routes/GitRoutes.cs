using System.Globalization;
using AdoPulse.MockAdo.Protocol;
using AdoPulse.MockAdo.Rest;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Routes;

/// <summary>
/// Git (F-043): Repositories - List and Get Pull Requests By Project, from <see cref="PullRequestCatalog"/>.
/// Pull requests come newest first (by id, descending: the mock's choice, an open question), filtered by
/// <c>searchCriteria.status</c> (default active), paged by <c>$top</c> (default 101, the mock's choice) and <c>$skip</c>.
/// </summary>
public static class GitRoutes
{
    public const int DefaultTop = 101;

    /// <summary>Pushes per page when $top is not given: Learn states no default (open question).</summary>
    public const int DefaultPushTop = 100;

    private static readonly string[] _statuses = ["notSet", "active", "abandoned", "completed", "all"];

    public static RouteGroupBuilder MapGitRoutes(this RouteGroupBuilder projectApis)
    {
        ArgumentNullException.ThrowIfNull(projectApis);
        projectApis.MapGet("/git/repositories", (string collection, HttpContext context, SimulationEngine engine) =>
        {
            var (_, _, project, baseUrl) = Scope(context, collection, engine);
            var repositories = PullRequestCatalog.Repositories(project).Select(repository => Repository(repository, baseUrl, collection)).ToList();
            return Results.Json(new ListEnvelope<GitRepository>(repositories.Count, repositories));
        });
        projectApis.MapGet("/git/pullrequests", (string collection, HttpContext context, SimulationEngine engine) => PullRequests(context, collection, engine));
        // Pushes - List (F-050; Learn: GET {collection}/{project}/_apis/git/repositories/{repositoryId}/pushes), newest first.
        projectApis.MapGet("/git/repositories/{repositoryId}/pushes", (string collection, string repositoryId, HttpContext context, SimulationEngine engine) =>
            Pushes(context, collection, repositoryId, engine));
        // Commits - Get Commits (Learn: GET {collection}/{project}/_apis/git/repositories/{repositoryId}/commits, F-076).
        projectApis.MapGet("/git/repositories/{repositoryId}/commits", (string collection, string repositoryId, HttpContext context, SimulationEngine engine) =>
            Commits(context, collection, repositoryId, engine));
        // Get Pull Request By Id (Learn: GET {collection}/{project}/_apis/git/pullrequests/{pullRequestId}).
        projectApis.MapGet("/git/pullrequests/{pullRequestId}", (string collection, string pullRequestId, HttpContext context, SimulationEngine engine) =>
        {
            var (state, target, project, baseUrl) = Scope(context, collection, engine);
            var view = int.TryParse(pullRequestId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                ? PullRequestCatalog.AsOf(state, target).FirstOrDefault(candidate => candidate.Plan.Id == id && candidate.Plan.Repository.Project.Id == project.Id)
                : null;
            return view is null ? AdoErrors.PullRequestNotFound(pullRequestId) : Results.Json(Map(view, baseUrl, collection));
        });
        return projectApis;
    }

    private static IResult Pushes(HttpContext context, string collection, string repositoryId, SimulationEngine engine)
    {
        var query = context.Request.Query;
        if (!TryCount(query["$top"].ToString(), DefaultPushTop, out var top) || !TryCount(query["$skip"].ToString(), 0, out var skip))
        {
            return AdoErrors.InvalidParameter("$top and $skip must be whole numbers of at least 0.");
        }
        if (!TryDate(query["searchCriteria.fromDate"].ToString(), out var from) || !TryDate(query["searchCriteria.toDate"].ToString(), out var to))
        {
            return AdoErrors.InvalidParameter("searchCriteria.fromDate and searchCriteria.toDate must be dates.");
        }
        var (state, target, project, baseUrl) = Scope(context, collection, engine);
        var repository = PullRequestCatalog.Repositories(project).FirstOrDefault(candidate =>
            candidate.Id.ToString().Equals(repositoryId, StringComparison.OrdinalIgnoreCase) || candidate.Name.Equals(repositoryId, StringComparison.OrdinalIgnoreCase));
        if (repository is null)
        {
            return AdoErrors.RepositoryNotFound(repositoryId);
        }
        var mapped = Repository(repository, baseUrl, collection);
        var pushes = PushCatalog.AsOf(state, target)
            .Where(push => push.Repository.Id == repository.Id && (from is null || push.Date >= from) && (to is null || push.Date <= to))
            .Skip(skip).Take(top)
            .Select(push => new GitPush(push.Id, push.Date, Identity(push.User, baseUrl, collection), mapped,
                string.Create(CultureInfo.InvariantCulture, $"{mapped.Url}/pushes/{push.Id}")))
            .ToList();
        return Results.Json(new ListEnvelope<GitPush>(pushes.Count, pushes));
    }

    /// <summary>
    /// The repository's commits, newest first: one commit per push (the mock's pushes carry one commit each), by the
    /// pushing user. searchCriteria.fromDate and toDate filter on the commit date, and searchCriteria.$top and $skip
    /// page (Learn: the parameters may also be sent without the prefix).
    /// </summary>
    private static IResult Commits(HttpContext context, string collection, string repositoryId, SimulationEngine engine)
    {
        var query = context.Request.Query;
        string Value(string name) => query[$"searchCriteria.{name}"].ToString() is { Length: > 0 } prefixed ? prefixed : query[name].ToString();
        if (!TryCount(Value("$top"), DefaultPushTop, out var top) || !TryCount(Value("$skip"), 0, out var skip))
        {
            return AdoErrors.InvalidParameter("searchCriteria.$top and searchCriteria.$skip must be whole numbers of at least 0.");
        }
        if (!TryDate(Value("fromDate"), out var from) || !TryDate(Value("toDate"), out var to))
        {
            return AdoErrors.InvalidParameter("searchCriteria.fromDate and searchCriteria.toDate must be dates.");
        }
        var (state, target, project, baseUrl) = Scope(context, collection, engine);
        var repository = PullRequestCatalog.Repositories(project).FirstOrDefault(candidate =>
            candidate.Id.ToString().Equals(repositoryId, StringComparison.OrdinalIgnoreCase) || candidate.Name.Equals(repositoryId, StringComparison.OrdinalIgnoreCase));
        if (repository is null)
        {
            return AdoErrors.RepositoryNotFound(repositoryId);
        }
        var mapped = Repository(repository, baseUrl, collection);
        var commits = PushCatalog.AsOf(state, target)
            .Where(push => push.Repository.Id == repository.Id && (from is null || push.Date > from) && (to is null || push.Date < to))
            .Skip(skip).Take(top)
            .Select(push =>
            {
                var id = CommitId(push.Id);
                var who = new GitUserDate(MockIdentity.DisplayName(push.User),
                    string.Create(CultureInfo.InvariantCulture, $"user{push.User:00}@mock.example"), push.Date);
                return new GitCommitRef(id, who, who, string.Create(CultureInfo.InvariantCulture, $"Change {push.Id}"), false,
                    $"{mapped.Url}/commits/{id}", $"{mapped.RemoteUrl}/commit/{id}");
            })
            .ToList();
        return Results.Json(new ListEnvelope<GitCommitRef>(commits.Count, commits));
    }

    /// <summary>A 40-character hex commit id derived from the push id, so the same push always gives the same commit.</summary>
    private static string CommitId(int push) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(BitConverter.GetBytes(push)).AsSpan(0, 20));

    private static bool TryDate(string text, out DateTimeOffset? value)
    {
        value = null;
        if (text.Length == 0)
        {
            return true;
        }
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            value = parsed;
            return true;
        }
        return false;
    }

    private static IResult PullRequests(HttpContext context, string collection, SimulationEngine engine)
    {
        var query = context.Request.Query;
        var status = query["searchCriteria.status"].ToString() is { Length: > 0 } text ? text : "active";
        if (!_statuses.Contains(status, StringComparer.OrdinalIgnoreCase))
        {
            return AdoErrors.InvalidParameter($"The value '{status}' for searchCriteria.status is not valid.");
        }
        if (!TryCount(query["$top"].ToString(), DefaultTop, out var top) || !TryCount(query["$skip"].ToString(), 0, out var skip))
        {
            return AdoErrors.InvalidParameter("$top and $skip must be whole numbers of at least 0.");
        }
        var (state, target, project, baseUrl) = Scope(context, collection, engine);
        var wanted = status.ToLowerInvariant();
        var views = PullRequestCatalog.AsOf(state, target)
            .Where(view => view.Plan.Repository.Project.Id == project.Id)
            // notSet matches nothing: every pull request has a status.
            .Where(view => wanted is "all" || view.Status == wanted)
            .Skip(skip).Take(top)
            .Select(view => Map(view, baseUrl, collection))
            .ToList();
        return Results.Json(new ListEnvelope<GitPullRequest>(views.Count, views));
    }

    private static GitPullRequest Map(PullRequestView view, string baseUrl, string collection)
    {
        var plan = view.Plan;
        var repository = Repository(plan.Repository, baseUrl, collection);
        var id = plan.Id.ToString(CultureInfo.InvariantCulture);
        return new GitPullRequest(
            plan.Id, plan.Id, view.Status, Identity(plan.Author, baseUrl, collection), plan.Created, view.Closed, plan.Title,
            string.Create(CultureInfo.InvariantCulture, $"refs/heads/feature/{plan.Id}"), "refs/heads/main",
            view.Status == PullRequestCatalog.Active && plan.Conflicts ? "conflicts" : "succeeded",
            plan.Draft, $"{repository.Url}/pullRequests/{id}", repository,
            [.. view.Votes.Select(vote =>
            {
                var identity = Identity(vote.Reviewer.User, baseUrl, collection);
                return new IdentityRefWithVote(identity.Id, identity.DisplayName, identity.UniqueName, identity.Url,
                    $"{repository.Url}/pullRequests/{id}/reviewers/{identity.Id}", vote.Vote, vote.Reviewer.Required, HasDeclined: false, IsFlagged: false);
            })],
            SupportsIterations: true);
    }

    private static GitRepository Repository(RepositoryState repository, string baseUrl, string collection)
    {
        var apis = $"{baseUrl}/{Uri.EscapeDataString(collection)}/{repository.Project.Id}/_apis/git/repositories/{repository.Id}";
        var web = $"{baseUrl}/{Uri.EscapeDataString(collection)}/{Uri.EscapeDataString(repository.Project.Name)}/_git/{Uri.EscapeDataString(repository.Name)}";
        return new GitRepository(repository.Id, repository.Name, apis, AdoMapper.Project(repository.Project, baseUrl, collection),
            "refs/heads/main", 1_048_576L * (1 + (repository.Name.Length % 7)), web, web, IsDisabled: false, IsFork: false);
    }

    public static IdentityRef Identity(int user, string baseUrl, string collection)
    {
        var id = MockIdentity.Id(user);
        return new IdentityRef(id.ToString(), MockIdentity.DisplayName(user), MockIdentity.UniqueName(user), MockIdentity.Url(baseUrl, collection, id));
    }

    private static bool TryCount(string text, int fallback, out int value)
    {
        if (text.Length == 0)
        {
            value = fallback;
            return true;
        }
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static (SimulationState State, CollectionState Collection, ProjectState Project, string BaseUrl) Scope(
        HttpContext context, string collection, SimulationEngine engine)
    {
        var state = engine.Current;
        var target = state.Collections.First(candidate => string.Equals(candidate.Name, collection, StringComparison.OrdinalIgnoreCase));
        var request = context.Request;
        return (state, target, (ProjectState)context.Items[ProjectFilter.ItemKey]!, $"{request.Scheme}://{request.Host}{request.PathBase}");
    }
}
