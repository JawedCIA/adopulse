using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Rest;

/// <summary>
/// Turns engine state into the REST shapes. Values the docs don't pin down (provisioningState,
/// planType, jobName, capability keys, URL formats) are listed under Open questions in docs/MOCK-ADO.md.
/// </summary>
public static class AdoMapper
{
    public const string ProvisioningState = "Provisioned";
    public const string PlanType = "Build";
    public const string JobName = "Build";

    public static TeamProjectReference Project(ProjectState project, string baseUrl, string collection)
    {
        ArgumentNullException.ThrowIfNull(project);
        return new(project.Id, project.Name, Description: null,
            $"{baseUrl}/{Uri.EscapeDataString(collection)}/_apis/projects/{project.Id}", "wellFormed",
            project.Revision, "private", project.CreatedOn);
    }

    /// <summary>A scenario's pending project (F-051): an id stable for its collection and name, last updated hoursAgo before now.</summary>
    public static TeamProjectReference PendingProject(PendingProjectScenario project, string baseUrl, string collection, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(project);
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{collection}/{project.Name}"));
        var id = new Guid(hash.AsSpan(0, 16));
        return new(id, project.Name, Description: null, $"{baseUrl}/{Uri.EscapeDataString(collection)}/_apis/projects/{id}", project.State,
            Revision: 1, "private", now.AddHours(-project.HoursAgo));
    }

    public static TaskAgentPool Pool(PoolState pool)
    {
        ArgumentNullException.ThrowIfNull(pool);
        return new(pool.Id, pool.Name, pool.Agents.Length, IsHosted: false, IsLegacy: false, "automation",
            AutoProvision: false, AutoUpdate: true, pool.CreatedOn, pool.Scope, "none");
    }

    public static TaskAgent Agent(PoolState pool, AgentState agent, bool includeAssigned, bool includeLastCompleted, bool includeCapabilities)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(agent);

        var assigned = includeAssigned && agent.AssignedRequestId is long id
            ? pool.Jobs.FirstOrDefault(job => job.RequestId == id)
            : null;
        var lastCompleted = includeLastCompleted ? agent.LastCompletedRequest : null;

        return new(agent.Id, agent.Name, agent.Version, agent.OsDescription, agent.Enabled, Status(agent.Status),
            ProvisioningState, MaxParallelism: 1, agent.CreatedOn, agent.StatusChangedOn,
            assigned is null ? null : JobRequest(pool, assigned),
            lastCompleted is null ? null : JobRequest(pool, lastCompleted),
            includeCapabilities ? Capabilities(agent) : null);
    }

    public static TaskAgentJobRequest JobRequest(PoolState pool, JobRequestState job)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(job);

        var agent = job.AgentId is int agentId ? pool.Agents.FirstOrDefault(candidate => candidate.Id == agentId) : null;
        return new(job.RequestId, job.QueueTime, job.AssignTime, job.AssignTime, job.FinishTime,
            job.Result is { } result ? Result(result) : null, PlanType, job.PlanId, job.JobId, JobName,
            job.ProjectId, job.PoolId, new TaskOrchestrationOwner(job.DefinitionId, job.DefinitionName),
            new TaskOrchestrationOwner(job.BuildId, job.BuildNumber),
            agent is null ? null : new TaskAgentReference(agent.Id, agent.Name, agent.Version, agent.Enabled,
                Status(agent.Status), agent.OsDescription, ProvisioningState));
    }

    public static string Status(AgentStatus status) => status == AgentStatus.Online ? "online" : "offline";

    public static string Result(JobOutcome outcome) => outcome switch
    {
        JobOutcome.Succeeded => "succeeded",
        JobOutcome.SucceededWithIssues => "succeededWithIssues",
        JobOutcome.Failed => "failed",
        JobOutcome.Canceled => "canceled",
        _ => "abandoned",
    };

    /// <summary>
    /// Agent.OS takes the three values Microsoft Learn lists for the Agent.OS variable (Windows_NT, Darwin, Linux); an
    /// agent whose description is none of those sends no Agent.OS, so the app's Other family can be seen (F-098).
    /// </summary>
    private static Dictionary<string, string> Capabilities(AgentState agent)
    {
        var capabilities = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Agent.Name"] = agent.Name,
            ["Agent.Version"] = agent.Version,
        };
        var os = agent.OsDescription.StartsWith("Microsoft Windows", StringComparison.Ordinal) ? "Windows_NT"
            : agent.OsDescription.StartsWith("Darwin", StringComparison.Ordinal) ? "Darwin"
            : agent.OsDescription.StartsWith("Linux", StringComparison.Ordinal) ? "Linux"
            : null;
        if (os is not null)
        {
            capabilities["Agent.OS"] = os;
        }

        return capabilities;
    }
}
