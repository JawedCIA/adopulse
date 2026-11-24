namespace AdoPulse.Data;

/// <summary>The conditions an alert rule can watch (F-061).</summary>
public static class AlertConditions
{
    /// <summary>A pool has no idle online agent (or no agents at all).</summary>
    public const string IdleAgents = "idleAgents";

    /// <summary>p95 wait in the last hour over the threshold, in minutes.</summary>
    public const string WaitP95 = "waitP95";

    /// <summary>At least the threshold of failed runs in the last hour.</summary>
    public const string FailedRuns = "failedRuns";

    /// <summary>A collector job is late or failing.</summary>
    public const string Collector = "collector";

    /// <summary>The Azure DevOps server is down or degraded.</summary>
    public const string Platform = "platform";

    /// <summary>A deployment to a Production-tier environment failed.</summary>
    public const string ProductionDeploymentFailed = "productionDeploymentFailed";

    /// <summary>At least the threshold of offline agents in a pool.</summary>
    public const string AgentsOffline = "agentsOffline";

    public static readonly IReadOnlyList<string> All = [IdleAgents, WaitP95, FailedRuns, Collector, Platform, ProductionDeploymentFailed, AgentsOffline];
}

/// <summary>An alert rule of one connection (F-061): whether it is on, its threshold, and where its alerts go.</summary>
public sealed class AlertRule
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    /// <summary>One of <see cref="AlertConditions"/>; one rule per connection and condition.</summary>
    public required string Condition { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>The threshold for conditions that take one (minutes, runs, or agents); null for the others.</summary>
    public double? Threshold { get; set; }

    public bool InApp { get; set; } = true;

    public bool Email { get; set; }

    public bool Webhook { get; set; }

    /// <summary>Email addresses, separated by commas, at most 2000 characters.</summary>
    public string? Recipients { get; set; }
}

/// <summary>The alert rule set of one connection: its version changes on every save (409 on a stale save).</summary>
public sealed class AlertRuleSet
{
    public Guid ProfileId { get; set; }

    public Guid Version { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public required string UpdatedBy { get; set; }
}

/// <summary>
/// Where alerts are sent (F-061), one row for the whole app: the SMTP relay and the webhook. The password and the
/// webhook secret are stored encrypted and never returned.
/// </summary>
public sealed class AlertSettings
{
    /// <summary>Always <see cref="SingletonId"/>.</summary>
    public int Id { get; set; }

    public const int SingletonId = 1;

    public string? SmtpHost { get; set; }

    public int SmtpPort { get; set; } = 587;

    /// <summary>startTls or implicit; plain text is never allowed.</summary>
    public string SmtpTls { get; set; } = "startTls";

    public string? SmtpFrom { get; set; }

    public string? SmtpUsername { get; set; }

    public string? SmtpProtectedPassword { get; set; }

    public string? WebhookUrl { get; set; }

    public string? WebhookProtectedSecret { get; set; }

    /// <summary>A PEM bundle of internal CAs trusted for these destinations (never a way to skip validation).</summary>
    public string? TrustedCaBundlePath { get; set; }

    public Guid Version { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public string? UpdatedBy { get; set; }
}

/// <summary>
/// An alert (F-061): one rule's condition true for one subject (a pool, a job, an environment, or the whole
/// connection), from when it opened until it resolved; Operators acknowledge it.
/// </summary>
public sealed class Alert
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Condition { get; set; }

    /// <summary>What the alert is about, for matching: such as the collection and pool id; empty for the connection.</summary>
    public required string SubjectKey { get; set; }

    /// <summary>What the alert is about, for people: such as the pool's name.</summary>
    public required string Subject { get; set; }

    /// <summary>What was measured when it opened, at most 500 characters.</summary>
    public required string Summary { get; set; }

    public DateTimeOffset OpenedAt { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }

    public DateTimeOffset? AcknowledgedAt { get; set; }

    public string? AcknowledgedBy { get; set; }

    /// <summary>The acknowledging user's note, at most 500 characters.</summary>
    public string? Note { get; set; }
}

/// <summary>One notification of an alert on one channel: sent, failed (with why), or dropped by the hourly cap.</summary>
public sealed class AlertNotification
{
    public long Id { get; set; }

    public long AlertId { get; set; }

    /// <summary>email or webhook.</summary>
    public required string Channel { get; set; }

    /// <summary>opened or resolved.</summary>
    public required string Event { get; set; }

    public DateTimeOffset At { get; set; }

    /// <summary>sent, failed, or dropped.</summary>
    public required string Outcome { get; set; }

    /// <summary>Why it failed, written by AdoPulse, never containing a secret; at most 500 characters.</summary>
    public string? Error { get; set; }
}
