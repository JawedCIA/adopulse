using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Alerting;

/// <summary>
/// Evaluates one connection's alert rules (F-061). Missing rules are created with their defaults. For each enabled
/// rule, a subject whose condition holds and has no open alert opens one; an open alert whose subject no longer holds
/// resolves; a subject without data is left as it is. A disabled rule opens nothing and resolves its open alerts
/// without notifying. Opening and resolving notify the rule's channels that are set up, up to
/// <see cref="AlertingOptions.MaxPerChannelPerHour"/> per channel; the rest are recorded as dropped.
/// </summary>
public sealed class AlertEngine(
    AdoPulseDbContext db, AlertFindings findings, IEnumerable<IAlertChannel> channels, IOptions<AlertingOptions> options, TimeProvider time)
{
    public const string Opened = "opened";
    public const string Resolved = "resolved";

    private static readonly Dictionary<string, double> _thresholds = new()
    {
        [AlertConditions.WaitP95] = 5,
        [AlertConditions.FailedRuns] = 1,
        [AlertConditions.AgentsOffline] = 1,
    };

    /// <summary>The default threshold of a condition that takes one, else null.</summary>
    public static double? DefaultThreshold(string condition) => _thresholds.TryGetValue(condition, out var value) ? value : null;

    public async Task RunAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var rules = await EnsureRulesAsync(db, profile.Id, cancellationToken);
        var now = time.GetUtcNow();
        var open = await db.Alerts.Where(alert => alert.ProfileId == profile.Id && alert.ResolvedAt == null).ToListAsync(cancellationToken);
        var found = await findings.FindAsync(profile, rules.Where(rule => rule.Value.Enabled).ToDictionary(), cancellationToken);
        var notify = new List<(Alert Alert, AlertRule Rule, string Event)>();

        foreach (var rule in rules.Values)
        {
            var mine = open.Where(alert => alert.Condition == rule.Condition).ToList();
            if (!rule.Enabled)
            {
                foreach (var alert in mine)
                {
                    alert.ResolvedAt = now;
                }
                continue;
            }
            if (!found.TryGetValue(rule.Condition, out var subjects))
            {
                continue;
            }
            foreach (var subject in subjects)
            {
                var current = mine.FirstOrDefault(alert => alert.SubjectKey == subject.SubjectKey);
                if (subject.Holds && current is null)
                {
                    var alert = new Alert
                    {
                        ProfileId = profile.Id,
                        Condition = rule.Condition,
                        SubjectKey = subject.SubjectKey,
                        Subject = subject.Subject,
                        Summary = subject.Summary.Length <= 500 ? subject.Summary : subject.Summary[..500],
                        OpenedAt = now,
                    };
                    db.Alerts.Add(alert);
                    notify.Add((alert, rule, Opened));
                }
                else if (!subject.Holds && current is not null)
                {
                    current.ResolvedAt = now;
                    notify.Add((current, rule, Resolved));
                }
            }
        }
        await db.SaveChangesAsync(cancellationToken);
        await NotifyAsync(profile, notify, cancellationToken);
    }

    /// <summary>A connection's rules, one per condition, creating any that are missing with their defaults.</summary>
    public static async Task<Dictionary<string, AlertRule>> EnsureRulesAsync(AdoPulseDbContext db, Guid profileId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rules = await db.AlertRules.Where(rule => rule.ProfileId == profileId).ToDictionaryAsync(rule => rule.Condition, cancellationToken);
        foreach (var condition in AlertConditions.All.Where(condition => !rules.ContainsKey(condition)))
        {
            var rule = new AlertRule { ProfileId = profileId, Condition = condition, Threshold = DefaultThreshold(condition) };
            db.AlertRules.Add(rule);
            rules[condition] = rule;
        }
        await db.SaveChangesAsync(cancellationToken);
        return rules;
    }

    private async Task NotifyAsync(ConnectionProfile profile, List<(Alert Alert, AlertRule Rule, string Event)> notify, CancellationToken cancellationToken)
    {
        if (notify.Count == 0)
        {
            return;
        }
        var settings = await db.AlertSettings.AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? new AlertSettings();
        foreach (var (alert, rule, kind) in notify)
        {
            foreach (var channel in channels.Where(channel => channel.IsOn(rule) && channel.IsConfigured(settings)))
            {
                var hourAgo = time.GetUtcNow().AddHours(-1);
                var spent = await db.AlertNotifications.CountAsync(
                    notification => notification.Channel == channel.Name && notification.At >= hourAgo && notification.Outcome != "dropped", cancellationToken);
                var record = new AlertNotification { AlertId = alert.Id, Channel = channel.Name, Event = kind, At = time.GetUtcNow(), Outcome = "sent" };
                if (spent >= options.Value.MaxPerChannelPerHour)
                {
                    record.Outcome = "dropped";
                    record.Error = $"More than {options.Value.MaxPerChannelPerHour} notifications on this channel in the last hour.";
                }
                else
                {
                    try
                    {
                        await channel.SendAsync(new AlertMessage(kind, alert, profile.Name, Recipients(rule)), settings, cancellationToken);
                    }
                    catch (AlertDeliveryException error)
                    {
                        record.Outcome = "failed";
                        record.Error = error.Message.Length <= 500 ? error.Message : error.Message[..500];
                    }
                }
                db.AlertNotifications.Add(record);
                await db.SaveChangesAsync(cancellationToken);
            }
        }
    }

    /// <summary>A rule's email recipients, from its comma-separated list.</summary>
    public static IReadOnlyList<string> Recipients(AlertRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return [.. (rule.Recipients ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }
}
