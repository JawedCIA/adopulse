namespace AdoPulse.Api.Alerting;

/// <summary>An alert as listed: its rule, subject, what was measured, and its state (open, acknowledged, or resolved).</summary>
public sealed record AlertItem(
    long Id, string Condition, string Rule, string Subject, string Summary, string State, DateTimeOffset OpenedAt, DateTimeOffset? ResolvedAt,
    DateTimeOffset? AcknowledgedAt, string? AcknowledgedBy, string? Note);

/// <summary>GET /api/alerts: the alerts, how many are open and acknowledged, and notifications dropped in the last day.</summary>
public sealed record AlertsResponse(Guid ConnectionId, int Days, int Open, int Acknowledged, int DroppedLastDay, IReadOnlyList<AlertItem> Alerts);

public sealed record AcknowledgeRequest(string? Note);

/// <summary>A rule as the editor shows it; <see cref="ThresholdUnit"/> is minutes, runs, agents, or null.</summary>
public sealed record AlertRuleItem(
    string Condition, string Rule, bool Enabled, double? Threshold, string? ThresholdUnit, bool InApp, bool Email, bool Webhook, string? Recipients);

public sealed record AlertRulesResponse(Guid ConnectionId, string Version, bool EmailConfigured, bool WebhookConfigured, IReadOnlyList<AlertRuleItem> Rules);

public sealed record AlertRuleChange(string? Condition, bool Enabled, double? Threshold, bool InApp, bool Email, bool Webhook, string? Recipients);

/// <summary>PUT /api/admin/alerts/rules: the rules to change; rules left out stay as they are.</summary>
public sealed record AlertRulesRequest(string? Version, IReadOnlyList<AlertRuleChange>? Rules);

/// <summary>The destinations' settings; secrets are never returned, only whether they are set.</summary>
public sealed record AlertSettingsResponse(
    string Version, string? SmtpHost, int SmtpPort, string SmtpTls, string? SmtpFrom, string? SmtpUsername, bool HasSmtpPassword,
    string? WebhookUrl, bool HasWebhookSecret, string? TrustedCaBundlePath);

/// <summary>
/// PUT /api/admin/alerts/settings. A secret left out (null) is kept, an empty one clears it, any other value replaces it.
/// </summary>
public sealed record AlertSettingsRequest(
    string? Version, string? SmtpHost, int SmtpPort, string? SmtpTls, string? SmtpFrom, string? SmtpUsername, string? SmtpPassword,
    string? WebhookUrl, string? WebhookSecret, string? TrustedCaBundlePath);

public sealed record TestEmailRequest(string? To);

public sealed record AlertTestResult(bool Succeeded, string Message);
