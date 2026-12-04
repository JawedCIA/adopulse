using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AdoPulse.AzureDevOps.Dtos;
using AdoPulse.AzureDevOps.Http;

namespace AdoPulse.AzureDevOps;

/// <summary>
/// A typed Azure DevOps 7.0 client for one connection. Requests pass, outermost first, through the
/// circuit breaker and retries, the host allowlist, PAT authentication, and the response size cap,
/// then the socket handler (no redirects; Windows credentials for Negotiate only; TLS always validated).
/// </summary>
public sealed class AdoClient : IDisposable
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly AdoConnection _connection;
    private readonly AdoClientOptions _options;

    private AdoClient(HttpClient http, AdoConnection connection, AdoClientOptions options)
    {
        _http = http;
        _connection = connection;
        _options = options;
    }

    /// <summary>
    /// A client for <paramref name="connection"/>. Pass the profile's shared <paramref name="breaker"/> so
    /// failures are remembered across clients; <paramref name="transport"/> and <paramref name="hooks"/> are for tests.
    /// An <paramref name="observer"/> is told the area, outcome, and duration of every request (F-051).
    /// </summary>
    public static AdoClient Create(
        AdoConnection connection,
        AdoClientOptions? options = null,
        TimeProvider? time = null,
        CircuitBreaker? breaker = null,
        HttpMessageHandler? transport = null,
        AdoClientHooks? hooks = null,
        IRequestObserver? observer = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        options ??= new AdoClientOptions();
        time ??= TimeProvider.System;
        breaker ??= new CircuitBreaker(time, options.BreakerThreshold, options.BreakerOpenFor);

        HttpMessageHandler pipeline = new ResponseLimitHandler(options.MaxResponseBytes, transport ?? AdoTransport.Create(connection, options));
        if (connection.AuthMode == AdoAuthMode.Pat)
        {
            pipeline = new PatAuthHandler(connection.Secret ?? "", pipeline);
        }
        pipeline = new HostAllowlistHandler(connection.BaseUrl, pipeline);
        pipeline = new ResilienceHandler(options, breaker, time, hooks, pipeline);
        if (observer is not null)
        {
            pipeline = new MeasuringHandler(observer, breaker, time, pipeline);
        }

        var http = new HttpClient(pipeline, disposeHandler: true) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return new AdoClient(http, connection, options);
    }

    /// <summary>Projects in a collection, page by page.</summary>
    public IAsyncEnumerable<TeamProject> GetProjectsAsync(string collection, int pageSize, CancellationToken cancellationToken) =>
        GetPagedAsync<TeamProject>($"{Escape(collection)}/_apis/projects", pageSize, cancellationToken);

    /// <summary>A cheap read that shows the collection answers (F-051): Projects - List for one project.</summary>
    public async Task CheckReachableAsync(string collection, CancellationToken cancellationToken) =>
        await GetAsync<ListEnvelope<TeamProject>>($"{Escape(collection)}/_apis/projects?{Uri.EscapeDataString("$top")}=1", cancellationToken);

    /// <summary>Projects in one ProjectState, for example createPending (Projects - List stateFilter, F-051).</summary>
    public async Task<IReadOnlyList<TeamProject>> GetProjectsInStateAsync(string collection, string state, CancellationToken cancellationToken)
    {
        var projects = new List<TeamProject>();
        await foreach (var project in GetPagedAsync<TeamProject>(
            $"{Escape(collection)}/_apis/projects?stateFilter={Uri.EscapeDataString(state)}", 100, cancellationToken))
        {
            projects.Add(project);
        }
        return projects;
    }

    /// <summary>Descriptors per Read Identities request, so the address stays short.</summary>
    public const int MaxDescriptorsPerRead = 50;

    /// <summary>Identities found by a search (Identities - Read Identities, F-052).</summary>
    public async Task<IReadOnlyList<Identity>> ReadIdentitiesAsync(
        string collection, IdentitySearch search, string value, IdentityMembership membership, CancellationToken cancellationToken) =>
        (await GetAsync<ListEnvelope<Identity>>(
            $"{Escape(collection)}/_apis/identities?searchFilter={search}&filterValue={Uri.EscapeDataString(value)}&queryMembership={membership}",
            cancellationToken)).Value ?? [];

    /// <summary>Identities by descriptor (Identities - Read Identities, F-052), <see cref="MaxDescriptorsPerRead"/> at a time.</summary>
    public async Task<IReadOnlyList<Identity>> ReadIdentitiesByDescriptorsAsync(
        string collection, IReadOnlyList<string> descriptors, IdentityMembership membership, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(descriptors);
        var identities = new List<Identity>();
        foreach (var batch in descriptors.Distinct(StringComparer.OrdinalIgnoreCase).Chunk(MaxDescriptorsPerRead))
        {
            identities.AddRange((await GetAsync<ListEnvelope<Identity>>(
                $"{Escape(collection)}/_apis/identities?descriptors={Uri.EscapeDataString(string.Join(',', batch))}&queryMembership={membership}",
                cancellationToken)).Value ?? []);
        }
        return identities;
    }

    /// <summary>Identities by id (Identities - Read Identities, identityIds, F-052).</summary>
    public async Task<IReadOnlyList<Identity>> ReadIdentitiesByIdsAsync(
        string collection, IReadOnlyList<Guid> ids, IdentityMembership membership, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var identities = new List<Identity>();
        foreach (var batch in ids.Distinct().Chunk(MaxDescriptorsPerRead))
        {
            identities.AddRange((await GetAsync<ListEnvelope<Identity>>(
                $"{Escape(collection)}/_apis/identities?identityIds={string.Join(',', batch.Select(id => id.ToString("D")))}&queryMembership={membership}",
                cancellationToken)).Value ?? []);
        }
        return identities;
    }

    /// <summary>The project's teams (Teams - Get Teams, F-052), every page.</summary>
    public async Task<IReadOnlyList<WebApiTeam>> GetTeamsAsync(string collection, string project, CancellationToken cancellationToken)
    {
        var teams = new List<WebApiTeam>();
        for (var skip = 0; ; skip += 100)
        {
            var page = (await GetAsync<ListEnvelope<WebApiTeam>>(
                $"{Escape(collection)}/_apis/projects/{Escape(project)}/teams?{Uri.EscapeDataString("$top")}=100&{Uri.EscapeDataString("$skip")}={skip.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                cancellationToken)).Value ?? [];
            teams.AddRange(page);
            if (page.Count < 100 || skip >= 10_000)
            {
                return teams;
            }
        }
    }

    /// <summary>A team's members and whether each is a team admin (Teams - Get Team Members, F-052).</summary>
    public async Task<IReadOnlyList<TeamMember>> GetTeamMembersAsync(string collection, string project, Guid teamId, CancellationToken cancellationToken) =>
        (await GetAsync<ListEnvelope<TeamMember>>($"{Escape(collection)}/_apis/projects/{Escape(project)}/teams/{teamId:D}/members", cancellationToken)).Value ?? [];

    /// <summary>Agent pools in a collection.</summary>
    public async Task<IReadOnlyList<AgentPool>> GetPoolsAsync(string collection, CancellationToken cancellationToken) =>
        (await GetAsync<ListEnvelope<AgentPool>>($"{Escape(collection)}/_apis/distributedtask/pools", cancellationToken)).Value ?? [];

    /// <summary>Agents in a pool, with their current and last job and their system capabilities.</summary>
    public async Task<IReadOnlyList<Agent>> GetAgentsAsync(string collection, int poolId, CancellationToken cancellationToken) =>
        (await GetAsync<ListEnvelope<Agent>>(
            $"{Escape(collection)}/_apis/distributedtask/pools/{poolId}/agents?includeCapabilities=true&includeAssignedRequest=true&includeLastCompletedRequest=true",
            cancellationToken)).Value ?? [];

    /// <summary>Queued, running, and recently finished job requests in a pool.</summary>
    public async Task<IReadOnlyList<JobRequest>> GetJobRequestsAsync(string collection, int poolId, CancellationToken cancellationToken) =>
        (await GetAsync<ListEnvelope<JobRequest>>($"{Escape(collection)}/_apis/distributedtask/pools/{poolId}/jobrequests", cancellationToken)).Value ?? [];

    /// <summary>A project's environments (Environments - List, F-067), every page.</summary>
    public async Task<IReadOnlyList<EnvironmentInstance>> GetEnvironmentsAsync(string collection, string project, int pageSize, CancellationToken cancellationToken)
    {
        var environments = new List<EnvironmentInstance>();
        await foreach (var environment in GetPagedAsync<EnvironmentInstance>(
            $"{Escape(collection)}/{Escape(project)}/_apis/distributedtask/environments", pageSize, cancellationToken))
        {
            environments.Add(environment);
        }
        return environments;
    }

    /// <summary>
    /// An environment's deployment records (Environment Deployment Records - List, F-067), page by page in the
    /// server's order. This operation pages with <c>top</c>, not <c>$top</c> (Learn).
    /// </summary>
    public IAsyncEnumerable<EnvironmentDeploymentRecord> GetDeploymentRecordsAsync(
        string collection, string project, int environmentId, int pageSize, CancellationToken cancellationToken) =>
        GetPagedAsync<EnvironmentDeploymentRecord>(
            $"{Escape(collection)}/{Escape(project)}/_apis/distributedtask/environments/{environmentId}/environmentdeploymentrecords",
            pageSize, cancellationToken, topName: "top");

    /// <summary>
    /// An environment's newest deployment records (F-088): one request of <paramref name="top"/> in the server's order,
    /// never a next page. Records not finished yet have no finishTime (and no startTime while they wait).
    /// </summary>
    public async Task<IReadOnlyList<EnvironmentDeploymentRecord>> GetNewestDeploymentRecordsAsync(
        string collection, string project, int environmentId, int top, CancellationToken cancellationToken) =>
        (await GetAsync<ListEnvelope<EnvironmentDeploymentRecord>>(
            $"{Escape(collection)}/{Escape(project)}/_apis/distributedtask/environments/{environmentId}/environmentdeploymentrecords?top={top}",
            cancellationToken)).Value ?? [];

    /// <summary>A project's classic release pipelines with their stages (Release Definitions - List, $expand=Environments; F-067).</summary>
    public async Task<IReadOnlyList<ReleaseDefinition>> GetReleaseDefinitionsAsync(string collection, string project, CancellationToken cancellationToken)
    {
        var definitions = new List<ReleaseDefinition>();
        await foreach (var definition in GetPagedAsync<ReleaseDefinition>(
            $"{Escape(collection)}/{Escape(project)}/_apis/release/definitions?{Uri.EscapeDataString("$expand")}=Environments", 100, cancellationToken))
        {
            definitions.Add(definition);
        }
        return definitions;
    }

    /// <summary>
    /// One page of a project's classic release deployments (Deployments - List, F-067), oldest first by start time from
    /// <paramref name="minStartedTime"/>. Learn does not say how a next continuation token is returned, so callers page
    /// by moving the start time on.
    /// </summary>
    public async Task<IReadOnlyList<ReleaseDeploymentRecord>> GetReleaseDeploymentsAsync(
        string collection, string project, DateTimeOffset minStartedTime, int top, CancellationToken cancellationToken)
    {
        var since = Uri.EscapeDataString(minStartedTime.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        return (await GetAsync<ListEnvelope<ReleaseDeploymentRecord>>(
            $"{Escape(collection)}/{Escape(project)}/_apis/release/deployments?queryOrder=ascending&minStartedTime={since}&{Uri.EscapeDataString("$top")}={top}",
            cancellationToken)).Value ?? [];
    }

    /// <summary>
    /// One page of a project's classic release deployments with a DeploymentStatus (F-088), newest first, optionally only
    /// those modified from <paramref name="minModifiedTime"/>. Not paged on: Learn does not say how a next continuation
    /// token is returned.
    /// </summary>
    public async Task<IReadOnlyList<ReleaseDeploymentRecord>> GetActiveReleaseDeploymentsAsync(
        string collection, string project, string deploymentStatus, DateTimeOffset? minModifiedTime, int top, CancellationToken cancellationToken)
    {
        var since = minModifiedTime is { } time
            ? "&minModifiedTime=" + Uri.EscapeDataString(time.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture))
            : "";
        return (await GetAsync<ListEnvelope<ReleaseDeploymentRecord>>(
            $"{Escape(collection)}/{Escape(project)}/_apis/release/deployments?deploymentStatus={Uri.EscapeDataString(deploymentStatus)}{since}" +
            $"&queryOrder=descending&{Uri.EscapeDataString("$top")}={top}",
            cancellationToken)).Value ?? [];
    }

    /// <summary>
    /// A project's builds with the given status, page by page. Completed builds come in finish order
    /// from <paramref name="minTime"/> (which then filters on the finish time); in-progress builds in
    /// start order.
    /// </summary>
    public IAsyncEnumerable<Build> GetBuildsAsync(
        string collection, string project, string status, DateTimeOffset? minTime, int pageSize, CancellationToken cancellationToken)
    {
        var order = status == BuildStatus.Completed ? "finishTimeAscending" : "startTimeAscending";
        var query = $"statusFilter={Uri.EscapeDataString(status)}&queryOrder={order}"
            + (minTime is { } since ? $"&minTime={Uri.EscapeDataString(since.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture))}" : "");
        return GetPagedAsync<Build>($"{Escape(collection)}/{Escape(project)}/_apis/build/builds?{query}", pageSize, cancellationToken);
    }

    /// <summary>A build's timeline: its stages, phases, jobs, and tasks.</summary>
    public Task<Timeline> GetTimelineAsync(string collection, string project, int buildId, CancellationToken cancellationToken) =>
        GetAsync<Timeline>($"{Escape(collection)}/{Escape(project)}/_apis/build/builds/{buildId}/timeline", cancellationToken);

    /// <summary>
    /// Runs a WIQL query in a project and returns the work item ids in the query's order. WIQL is sent as a
    /// POST but only reads, so it is retried like a GET. <paramref name="timePrecision"/> compares dates
    /// with their time of day instead of by day.
    /// </summary>
    public async Task<IReadOnlyList<int>> QueryWiqlAsync(
        string collection, string project, string wiql, int top, bool timePrecision, CancellationToken cancellationToken)
    {
        var path = $"{Escape(collection)}/{Escape(project)}/_apis/wit/wiql?{Uri.EscapeDataString("$top")}={top}"
            + (timePrecision ? "&timePrecision=true" : "");
        using var request = new HttpRequestMessage(HttpMethod.Post, WithApiVersion(path))
        {
            Content = JsonContent.Create(new { query = wiql }),
        };
        request.Options.Set(ResilienceHandler.ReadOnlyRequest, true);
        var (body, _) = await SendAsync(request, cancellationToken);
        return [.. (Read<WiqlResult>(body).WorkItems ?? []).Select(item => item.Id)];
    }

    /// <summary>Work items by id (at most 200) with the given fields; ids that no longer exist are left out.</summary>
    /// <summary>
    /// Work items with their relations (F-041), at most 200 at a time: <c>$expand=relations</c> with the default
    /// fields, since whether the server accepts <c>fields</c> together with <c>$expand</c> is unconfirmed.
    /// </summary>
    public async Task<IReadOnlyList<WorkItem>> GetWorkItemsWithRelationsAsync(string collection, IReadOnlyList<int> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count is 0 or > MaxWorkItemsPerRead)
        {
            throw new ArgumentOutOfRangeException(nameof(ids), $"Read between 1 and {MaxWorkItemsPerRead} work items at a time.");
        }
        var path = $"{Escape(collection)}/_apis/wit/workitems?ids={string.Join(',', ids)}&{Uri.EscapeDataString("$expand")}=relations&errorPolicy=omit";
        return [.. ((await GetAsync<ListEnvelope<WorkItem?>>(path, cancellationToken)).Value ?? []).OfType<WorkItem>()];
    }

    public async Task<IReadOnlyList<WorkItem>> GetWorkItemsAsync(
        string collection, IReadOnlyList<int> ids, IReadOnlyList<string> fields, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(fields);
        if (ids.Count is 0 or > MaxWorkItemsPerRead)
        {
            throw new ArgumentOutOfRangeException(nameof(ids), $"Read between 1 and {MaxWorkItemsPerRead} work items at a time.");
        }
        var path = $"{Escape(collection)}/_apis/wit/workitems?ids={string.Join(',', ids)}"
            + $"&fields={string.Join(',', fields.Select(Uri.EscapeDataString))}&errorPolicy=omit";
        // With errorPolicy=omit a missing item may come back as null in its place; those are dropped.
        return [.. ((await GetAsync<ListEnvelope<WorkItem?>>(path, cancellationToken)).Value ?? []).OfType<WorkItem>()];
    }

    /// <summary>The most work items Work Items - List reads at once.</summary>
    public const int MaxWorkItemsPerRead = 200;

    /// <summary>A project's work item types.</summary>
    public async Task<IReadOnlyList<WorkItemType>> GetWorkItemTypesAsync(string collection, string project, CancellationToken cancellationToken) =>
        (await GetAsync<ListEnvelope<WorkItemType>>($"{Escape(collection)}/{Escape(project)}/_apis/wit/workitemtypes", cancellationToken)).Value ?? [];

    /// <summary>A work item type's states, each with its category.</summary>
    public async Task<IReadOnlyList<WorkItemStateColor>> GetWorkItemTypeStatesAsync(
        string collection, string project, string type, CancellationToken cancellationToken) =>
        (await GetAsync<ListEnvelope<WorkItemStateColor>>(
            $"{Escape(collection)}/{Escape(project)}/_apis/wit/workitemtypes/{Escape(type)}/states", cancellationToken)).Value ?? [];

    /// <summary>The Analytics OData version AdoPulse uses: the latest released one Server 2022 supports (F-044).</summary>
    public const string ODataVersion = "v2.0";

    /// <summary>Longest OData error message kept, so a server's text cannot flood the run record.</summary>
    private const int MaxODataMessage = 300;

    /// <summary>
    /// Work item counts by type and state for one project from Analytics (F-044): one aggregated query on the
    /// project-scoped WorkItems entity set. The query is a constant; the project is only an escaped path segment.
    /// </summary>
    public Task<IReadOnlyList<WorkItemTypeStateCount>> CountWorkItemsByTypeAndStateAsync(
        string collection, string project, CancellationToken cancellationToken) =>
        GetODataAsync<WorkItemTypeStateCount>(
            $"{Escape(collection)}/{Escape(project)}/_odata/{ODataVersion}/WorkItems?$apply=groupby((WorkItemType, State), aggregate($count as Count))",
            cancellationToken);

    /// <summary>
    /// The first bytes of an attachment (Attachments - Get, F-045), at most <paramref name="maxBytes"/>: the response is
    /// read as a stream and closed once they are in, so the rest of the file is never downloaded (Range requests are
    /// not documented for this API). Nothing is kept beyond what is returned.
    /// </summary>
    public async Task<byte[]> ReadAttachmentStartAsync(string collection, Guid attachmentId, int maxBytes, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        using var request = new HttpRequestMessage(HttpMethod.Get, WithApiVersion($"{Escape(collection)}/_apis/wit/attachments/{attachmentId:D}"));
        request.Headers.Accept.Clear();
        request.Headers.Accept.ParseAdd("application/octet-stream");
        request.Options.Set(ResponseLimitHandler.ReadAtMost, maxBytes);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw Failure(response.StatusCode, response.Headers.RetryAfter?.Delta);
        }
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        return bytes.Length <= maxBytes ? bytes : bytes[..maxBytes];
    }

    /// <summary>The project's Git repositories (Repositories - List, F-043).</summary>
    public async Task<IReadOnlyList<GitRepositoryReference>> GetRepositoriesAsync(string collection, string project, CancellationToken cancellationToken) =>
        (await GetAsync<ListEnvelope<GitRepositoryReference>>($"{Escape(collection)}/{Escape(project)}/_apis/git/repositories", cancellationToken)).Value ?? [];

    /// <summary>
    /// One page of the project's pull requests in a status (Get Pull Requests By Project, F-043). Api-version 7.0
    /// pages by <c>$top</c> and <c>$skip</c> only and has no time filter.
    /// </summary>
    public async Task<IReadOnlyList<GitPullRequest>> GetPullRequestsAsync(
        string collection, string project, string status, int top, int skip, CancellationToken cancellationToken) =>
        (await GetAsync<ListEnvelope<GitPullRequest>>(
            $"{Escape(collection)}/{Escape(project)}/_apis/git/pullrequests?searchCriteria.status={Uri.EscapeDataString(status)}" +
            $"&{Uri.EscapeDataString("$top")}={top.ToString(System.Globalization.CultureInfo.InvariantCulture)}" +
            $"&{Uri.EscapeDataString("$skip")}={skip.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            cancellationToken)).Value ?? [];

    /// <summary>
    /// One page of a repository's pushes from a time on (Pushes - List, F-050), with who pushed and when. Learn states no
    /// order or default page size, so callers page with <c>$top</c> and <c>$skip</c> until a short page.
    /// </summary>
    public async Task<IReadOnlyList<GitPush>> GetPushesAsync(
        string collection, string project, Guid repositoryId, DateTimeOffset from, int top, int skip, CancellationToken cancellationToken) =>
        (await GetAsync<ListEnvelope<GitPush>>(
            $"{Escape(collection)}/{Escape(project)}/_apis/git/repositories/{repositoryId:D}/pushes" +
            $"?searchCriteria.fromDate={Uri.EscapeDataString(from.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture))}" +
            $"&{Uri.EscapeDataString("$top")}={top.ToString(System.Globalization.CultureInfo.InvariantCulture)}" +
            $"&{Uri.EscapeDataString("$skip")}={skip.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            cancellationToken)).Value ?? [];

    /// <summary>Every build and YAML pipeline definition of a project (Definitions - List, F-076), a page at a time.</summary>
    public IAsyncEnumerable<BuildDefinitionReference> GetBuildDefinitionsAsync(
        string collection, string project, int pageSize, CancellationToken cancellationToken) =>
        GetPagedAsync<BuildDefinitionReference>($"{Escape(collection)}/{Escape(project)}/_apis/build/definitions", pageSize, cancellationToken);

    /// <summary>
    /// At most <paramref name="top"/> commits of a repository after <paramref name="from"/> (Commits - Get Commits,
    /// F-076), so a busy repository is never read in full. Learn documents neither the date format nor the order, so
    /// callers count only commits dated after the cutoff themselves.
    /// </summary>
    public async Task<IReadOnlyList<GitCommitRef>> GetCommitsAsync(
        string collection, string project, Guid repositoryId, DateTimeOffset from, int top, CancellationToken cancellationToken) =>
        (await GetAsync<ListEnvelope<GitCommitRef>>(
            $"{Escape(collection)}/{Escape(project)}/_apis/git/repositories/{repositoryId:D}/commits" +
            $"?searchCriteria.fromDate={Uri.EscapeDataString(from.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture))}" +
            $"&searchCriteria.{Uri.EscapeDataString("$top")}={top.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            cancellationToken)).Value ?? [];

    /// <summary>One pull request by id (Get Pull Request By Id, F-043): how a pull request that left the open set ended.</summary>
    public Task<GitPullRequest> GetPullRequestAsync(string collection, string project, int pullRequestId, CancellationToken cancellationToken) =>
        GetAsync<GitPullRequest>(
            $"{Escape(collection)}/{Escape(project)}/_apis/git/pullrequests/{pullRequestId.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
            cancellationToken);

    /// <summary>Analytics test entities exist only in the preview versions (F-042); this is the newest.</summary>
    public const string TestODataVersion = "v4.0-preview";

    /// <summary>Runs - Query allows at most this span between its two dates.</summary>
    public static readonly TimeSpan MaxTestRunWindow = TimeSpan.FromDays(7);

    /// <summary>Runs - Query returns at most this many runs per page.</summary>
    public const int MaxTestRunsPerPage = 100;

    /// <summary>
    /// Automated test runs last updated between two times at most 7 days apart (Runs - Query, F-042), every page.
    /// </summary>
    public IAsyncEnumerable<TestRun> QueryTestRunsAsync(
        string collection, string project, DateTimeOffset minLastUpdated, DateTimeOffset maxLastUpdated, CancellationToken cancellationToken)
    {
        if (maxLastUpdated < minLastUpdated || maxLastUpdated - minLastUpdated > MaxTestRunWindow)
        {
            throw new ArgumentOutOfRangeException(nameof(maxLastUpdated), "Runs - Query takes at most 7 days between its dates.");
        }
        var path = $"{Escape(collection)}/{Escape(project)}/_apis/test/runs" +
            $"?minLastUpdatedDate={Uri.EscapeDataString(minLastUpdated.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture))}" +
            $"&maxLastUpdatedDate={Uri.EscapeDataString(maxLastUpdated.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture))}" +
            "&isAutomated=true";
        return GetPagedAsync<TestRun>(path, MaxTestRunsPerPage, cancellationToken);
    }

    /// <summary>
    /// Flaky tests from Analytics (F-042): the project's build pipeline tests that both passed and failed since the
    /// given day (taken in UTC), with their summed counts, from one aggregated TestResultsDaily query.
    /// </summary>
    public Task<IReadOnlyList<FlakyTestRow>> GetFlakyTestsAsync(string collection, string project, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var day = since.UtcDateTime.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        var apply = $"filter(Workflow eq 'Build' and DateSK ge {day})" +
            "/groupby((Pipeline/PipelineName, Test/TestName, Test/ContainerName), aggregate(ResultCount with sum as ResultCount, " +
            "ResultPassCount with sum as ResultPassCount, ResultFailCount with sum as ResultFailCount, ResultFlakyCount with sum as ResultFlakyCount))" +
            "/filter(ResultPassCount gt 0 and ResultFailCount gt 0)";
        return GetODataAsync<FlakyTestRow>(
            $"{Escape(collection)}/{Escape(project)}/_odata/{TestODataVersion}/TestResultsDaily?$apply={Uri.EscapeDataString(apply)}",
            cancellationToken);
    }

    /// <summary>
    /// GETs an Analytics OData path (relative to the base URL; the version is in the path, so no api-version)
    /// and every page after it. A next page is followed only when its link stays under the base URL.
    /// A 410 (unsupported version) counts as not found; a refused query keeps the server's message, kept short.
    /// </summary>
    public async Task<IReadOnlyList<T>> GetODataAsync<T>(string path, CancellationToken cancellationToken)
    {
        var rows = new List<T>();
        var target = new Uri(_connection.BaseUrl, path);
        for (var page = 1; ; page++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, target);
            request.Headers.Accept.Clear();
            request.Headers.Accept.ParseAdd("application/json;odata.metadata=minimal");
            request.Headers.TryAddWithoutValidation("OData-MaxVersion", "4.0");
            using var response = await _http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw ODataFailure(response.StatusCode, body, response.Headers.RetryAfter?.Delta);
            }
            var result = Read<ODataPage<T>>(body);
            rows.AddRange(result.Value ?? []);
            if (string.IsNullOrEmpty(result.NextLink))
            {
                return rows;
            }
            if (!Uri.TryCreate(result.NextLink, UriKind.Absolute, out var next) || !UnderBaseUrl(next))
            {
                throw new AdoException(AdoErrorKind.InvalidResponse, "Analytics linked the next page outside the connection's base URL, so paging stopped.");
            }
            if (page >= _options.MaxPages)
            {
                throw new AdoException(AdoErrorKind.InvalidResponse, $"Paging stopped after {_options.MaxPages} pages.");
            }
            target = next;
        }
    }

    private bool UnderBaseUrl(Uri link)
    {
        var root = _connection.BaseUrl;
        var rootPath = root.AbsolutePath.EndsWith('/') ? root.AbsolutePath : root.AbsolutePath + "/";
        return string.Equals(link.Scheme, root.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(link.Host, root.Host, StringComparison.OrdinalIgnoreCase)
            && link.Port == root.Port
            && link.AbsolutePath.StartsWith(rootPath, StringComparison.Ordinal);
    }

    private static AdoException ODataFailure(HttpStatusCode status, byte[] body, TimeSpan? retryAfter)
    {
        if (status == HttpStatusCode.Gone)
        {
            return new(AdoErrorKind.NotFound, $"Analytics does not serve OData {ODataVersion} on this server (410).", status);
        }
        if (status == HttpStatusCode.BadRequest)
        {
            var message = ODataErrorMessage(body);
            return new(AdoErrorKind.InvalidResponse,
                message is null ? "Analytics refused the query (400)." : $"Analytics refused the query (400): {message}", status);
        }
        return Failure(status, retryAfter);
    }

    /// <summary>The message of an OData error body ({"error":{"code","message"}}), cut to a safe length.</summary>
    private static string? ODataErrorMessage(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.Object
                && error.TryGetProperty("message", out var message)
                && message.ValueKind == JsonValueKind.String
                && message.GetString() is { Length: > 0 } text)
            {
                return text.Length <= MaxODataMessage ? text : text[..MaxODataMessage] + "…";
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }

    /// <summary>
    /// GETs <paramref name="pathOrUrl"/> (relative to the base URL, or absolute) with the api-version and
    /// reads the JSON body. Any failure is an <see cref="AdoException"/>.
    /// </summary>
    public async Task<T> GetAsync<T>(string pathOrUrl, CancellationToken cancellationToken)
    {
        var (body, _) = await SendAsync(pathOrUrl, cancellationToken);
        return Read<T>(body);
    }

    /// <summary>Follows x-ms-continuationtoken until the server stops sending one.</summary>
    public async IAsyncEnumerable<T> GetPagedAsync<T>(
        string path, int pageSize, [EnumeratorCancellation] CancellationToken cancellationToken, string topName = "$top")
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? token = null;
        for (var page = 1; ; page++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var query = $"{Uri.EscapeDataString(topName)}={pageSize}" + (token is null ? "" : $"&continuationToken={Uri.EscapeDataString(token)}");
            var (body, next) = await SendAsync(path + (path.Contains('?', StringComparison.Ordinal) ? "&" : "?") + query, cancellationToken);
            foreach (var item in Read<ListEnvelope<T>>(body).Value ?? [])
            {
                yield return item;
            }

            if (string.IsNullOrEmpty(next))
            {
                yield break;
            }
            if (!seen.Add(next))
            {
                throw new AdoException(AdoErrorKind.InvalidResponse, "Azure DevOps sent the same continuation token twice, so paging stopped.");
            }
            if (page >= _options.MaxPages)
            {
                throw new AdoException(AdoErrorKind.InvalidResponse, $"Paging stopped after {_options.MaxPages} pages.");
            }
            token = next;
        }
    }

    public void Dispose() => _http.Dispose();

    private async Task<(byte[] Body, string? ContinuationToken)> SendAsync(string pathOrUrl, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, WithApiVersion(pathOrUrl));
        return await SendAsync(request, cancellationToken);
    }

    private async Task<(byte[] Body, string? ContinuationToken)> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var response = await _http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw Failure(response.StatusCode, response.Headers.RetryAfter?.Delta);
        }
        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var token = response.Headers.TryGetValues("x-ms-continuationtoken", out var values) ? values.FirstOrDefault() : null;
        return (body, token);
    }

    private Uri WithApiVersion(string pathOrUrl)
    {
        var target = Uri.TryCreate(pathOrUrl, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https"
            ? absolute
            : new Uri(_connection.BaseUrl, pathOrUrl);
        if (target.Query.Contains("api-version=", StringComparison.OrdinalIgnoreCase))
        {
            return target;
        }
        var separator = string.IsNullOrEmpty(target.Query) ? "?" : "&";
        return new Uri(target.AbsoluteUri + separator + "api-version=" + Uri.EscapeDataString(_connection.ApiVersion));
    }

    private static T Read<T>(byte[] body)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(body, _json)
                ?? throw new AdoException(AdoErrorKind.InvalidResponse, "Azure DevOps sent an empty response.");
        }
        catch (JsonException)
        {
            throw new AdoException(AdoErrorKind.InvalidResponse, "Azure DevOps sent a response AdoPulse could not read.");
        }
    }

    private static AdoException Failure(HttpStatusCode status, TimeSpan? retryAfter)
    {
        var code = (int)status;
        return code switch
        {
            >= 300 and < 400 => new(AdoErrorKind.InvalidResponse,
                $"Azure DevOps answered with a redirect ({code}), which AdoPulse does not follow. Check the base URL.", status),
            401 => new(AdoErrorKind.AuthFailed, "Azure DevOps refused the credentials (401).", status),
            403 => new(AdoErrorKind.Forbidden, "The account may not read this in Azure DevOps (403).", status),
            404 => new(AdoErrorKind.NotFound, "Azure DevOps has no such resource (404).", status),
            429 => new(AdoErrorKind.RateLimited, "Azure DevOps is limiting requests (429).", status, retryAfter),
            >= 500 => new(AdoErrorKind.Unavailable, $"Azure DevOps had a problem ({code}).", status),
            _ => new(AdoErrorKind.InvalidResponse, $"Azure DevOps rejected the request ({code}).", status),
        };
    }

    private static string Escape(string segment) => Uri.EscapeDataString(segment);

}
