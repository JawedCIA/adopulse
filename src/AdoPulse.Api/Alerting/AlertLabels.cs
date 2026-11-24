using AdoPulse.Data;

namespace AdoPulse.Api.Alerting;

/// <summary>A condition's name for people (F-061).</summary>
public static class AlertLabels
{
    public static string Of(string condition) => condition switch
    {
        AlertConditions.IdleAgents => "No idle agent in a pool",
        AlertConditions.WaitP95 => "Long queue wait",
        AlertConditions.FailedRuns => "Failed runs",
        AlertConditions.Collector => "Collector job late or failing",
        AlertConditions.Platform => "Azure DevOps down or degraded",
        AlertConditions.ProductionDeploymentFailed => "Production deployment failed",
        AlertConditions.AgentsOffline => "Agents offline",
        _ => condition,
    };
}
