using System.Globalization;
using AdoPulse.Api.Audit;
using AdoPulse.Api.Ops;
using AdoPulse.Api.Security;
using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Http;
using AdoPulse.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Alerting;

/// <summary>Alerting's Admin endpoints (F-061): the rules per connection, the destinations, and the test buttons.</summary>
public static partial class AlertEndpoints
{
    private static string? UnitOf(string condition) => condition switch
    {
        AlertConditions.WaitP95 => "minutes",
        AlertConditions.FailedRuns => "runs",
        AlertConditions.AgentsOffline => "agents",
        _ => null,
    };

    private static double MaxThreshold(string condition) => condition == AlertConditions.WaitP95 ? 1440 : 1000;

    private static void MapRules(RouteGroupBuilder admin)
    {
        admin.MapGet("/rules", async Task<Results<Ok<AlertRulesResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, AdoPulseDbContext db, IEnumerable<IAlertChannel> channels, CancellationToken cancellationToken) =>
            {
                var target = await OpsEndpoints.ResolveAsync(db, connectionId, null, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                return TypedResults.Ok(await RulesAsync(db, channels, target.Profile!, cancellationToken));
            })
            .WithName("GetAlertRules")
            .WithSummary("Admin only: a connection's alert rules, one per condition, and the version to send back with a change.");

        admin.MapPut("/rules", async Task<Results<Ok<AlertRulesResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, AlertRulesRequest request, HttpContext context, AdoPulseDbContext db, IEnumerable<IAlertChannel> channels,
                AuditWriter audit, TimeProvider time, CancellationToken cancellationToken) =>
            {
                var target = await OpsEndpoints.ResolveAsync(db, connectionId, null, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                var profile = target.Profile!;
                var current = await RulesAsync(db, channels, profile, cancellationToken);
                if (!string.Equals(request.Version, current.Version, StringComparison.OrdinalIgnoreCase))
                {
                    return TypedResults.Problem(title: "Changed by someone else",
                        detail: "The alert rules were changed after you loaded them. Reload and try again.", statusCode: StatusCodes.Status409Conflict);
                }
                foreach (var change in request.Rules ?? [])
                {
                    if (Invalid(change) is { } problem)
                    {
                        return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["rules"] = [problem] });
                    }
                }
                var rules = await AlertEngine.EnsureRulesAsync(db, profile.Id, cancellationToken);
                var described = new List<string>();
                foreach (var change in request.Rules ?? [])
                {
                    var rule = rules[change.Condition!];
                    rule.Enabled = change.Enabled;
                    rule.Threshold = change.Threshold;
                    rule.InApp = change.InApp;
                    rule.Email = change.Email;
                    rule.Webhook = change.Webhook;
                    rule.Recipients = Blank(change.Recipients);
                    var channelsOn = string.Join("/", new[] { (change.InApp, "in-app"), (change.Email, "email"), (change.Webhook, "webhook") }
                        .Where(channel => channel.Item1).Select(channel => channel.Item2));
                    described.Add($"{rule.Condition}: {(rule.Enabled ? "on" : "off")}"
                        + (rule.Threshold is { } threshold ? string.Create(CultureInfo.InvariantCulture, $", threshold {threshold}") : "")
                        + (channelsOn.Length > 0 ? $", {channelsOn}" : ""));
                }
                var actor = context.User.Identity?.Name ?? "unknown";
                var set = await db.AlertRuleSets.SingleOrDefaultAsync(candidate => candidate.ProfileId == profile.Id, cancellationToken);
                if (set is null)
                {
                    set = new AlertRuleSet { ProfileId = profile.Id, UpdatedBy = actor };
                    db.AlertRuleSets.Add(set);
                }
                set.Version = Guid.NewGuid();
                set.UpdatedAt = time.GetUtcNow();
                set.UpdatedBy = Cut(actor, 256);
                audit.Add(actor, context.Connection.RemoteIpAddress?.ToString(), "alertRules.update", "connection", profile.Id.ToString(),
                    described.Count == 0 ? "no change" : string.Join("; ", described));
                await db.SaveChangesAsync(cancellationToken);
                return TypedResults.Ok(await RulesAsync(db, channels, profile, cancellationToken));
            })
            .RequireAntiforgeryHeader()
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBodyBytes))
            .WithName("PutAlertRules")
            .WithSummary("Admin only: changes the listed alert rules; refused with 409 when they changed since they were loaded.")
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    /// <summary>Why a rule change is not valid, or null.</summary>
    private static string? Invalid(AlertRuleChange change)
    {
        if (change.Condition is null || !AlertConditions.All.Contains(change.Condition))
        {
            return $"Choose a condition: {string.Join(", ", AlertConditions.All)}.";
        }
        var label = AlertLabels.Of(change.Condition);
        if (UnitOf(change.Condition) is { } unit)
        {
            if (change.Threshold is not { } threshold || double.IsNaN(threshold) || threshold < 1 || threshold > MaxThreshold(change.Condition))
            {
                return string.Create(CultureInfo.InvariantCulture, $"{label}: choose a threshold from 1 to {MaxThreshold(change.Condition)} {unit}.");
            }
        }
        else if (change.Threshold is not null)
        {
            return $"{label} takes no threshold.";
        }
        if (change.Recipients is { Length: > 2000 })
        {
            return "Keep the recipients under 2000 characters.";
        }
        var recipients = AlertEngine.Recipients(new AlertRule { Condition = change.Condition, Recipients = change.Recipients });
        if (recipients.Any(address => !IsAddress(address)))
        {
            return $"{label}: every recipient must be an email address.";
        }
        return change.Email && recipients.Count == 0 ? $"{label}: email needs at least one recipient." : null;
    }

    private static async Task<AlertRulesResponse> RulesAsync(
        AdoPulseDbContext db, IEnumerable<IAlertChannel> channels, ConnectionProfile profile, CancellationToken cancellationToken)
    {
        var rules = await AlertEngine.EnsureRulesAsync(db, profile.Id, cancellationToken);
        var set = await db.AlertRuleSets.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.ProfileId == profile.Id, cancellationToken);
        var settings = await db.AlertSettings.AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? new AlertSettings();
        bool Configured(string name) => channels.FirstOrDefault(channel => channel.Name == name)?.IsConfigured(settings) ?? false;
        return new AlertRulesResponse(profile.Id, (set?.Version ?? Guid.Empty).ToString(), Configured(EmailChannel.ChannelName), Configured(WebhookChannel.ChannelName),
            [.. AlertConditions.All.Select(condition => rules[condition]).Select(rule => new AlertRuleItem(rule.Condition, AlertLabels.Of(rule.Condition), rule.Enabled,
                rule.Threshold, UnitOf(rule.Condition), rule.InApp, rule.Email, rule.Webhook, rule.Recipients))]);
    }

    private static void MapSettings(RouteGroupBuilder admin)
    {
        admin.MapGet("/settings", async (AdoPulseDbContext db, CancellationToken cancellationToken) =>
                TypedResults.Ok(Settings(await db.AlertSettings.AsNoTracking().SingleOrDefaultAsync(cancellationToken))))
            .WithName("GetAlertSettings")
            .WithSummary("Admin only: where alerts are sent (the SMTP relay and the webhook); secrets are never returned.");

        admin.MapPut("/settings", async Task<Results<Ok<AlertSettingsResponse>, ValidationProblem, ProblemHttpResult>> (
                AlertSettingsRequest request, HttpContext context, AdoPulseDbContext db, IAlertSecrets secrets, AuditWriter audit, TimeProvider time,
                CancellationToken cancellationToken) =>
            {
                var settings = await db.AlertSettings.SingleOrDefaultAsync(cancellationToken);
                if (!string.Equals(request.Version, Settings(settings).Version, StringComparison.OrdinalIgnoreCase))
                {
                    return TypedResults.Problem(title: "Changed by someone else",
                        detail: "The alert settings were changed after you loaded them. Reload and try again.", statusCode: StatusCodes.Status409Conflict);
                }
                if (SettingsErrors(request) is { Count: > 0 } errors)
                {
                    return TypedResults.ValidationProblem(errors);
                }
                if (settings is null)
                {
                    settings = new AlertSettings { Id = AlertSettings.SingletonId };
                    db.AlertSettings.Add(settings);
                }
                settings.SmtpHost = Blank(request.SmtpHost);
                settings.SmtpPort = request.SmtpPort;
                settings.SmtpTls = request.SmtpTls!;
                settings.SmtpFrom = Blank(request.SmtpFrom);
                settings.SmtpUsername = Blank(request.SmtpUsername);
                settings.WebhookUrl = Blank(request.WebhookUrl);
                settings.TrustedCaBundlePath = Blank(request.TrustedCaBundlePath);
                settings.SmtpProtectedPassword = Secret(request.SmtpPassword, secrets, settings.SmtpProtectedPassword, out var passwordChange);
                settings.WebhookProtectedSecret = Secret(request.WebhookSecret, secrets, settings.WebhookProtectedSecret, out var secretChange);
                var actor = context.User.Identity?.Name ?? "unknown";
                settings.Version = Guid.NewGuid();
                settings.UpdatedAt = time.GetUtcNow();
                settings.UpdatedBy = Cut(actor, 256);
                audit.Add(actor, context.Connection.RemoteIpAddress?.ToString(), "alertSettings.update", "alertSettings", null,
                    $"email {(settings.SmtpHost is null ? "off" : $"{settings.SmtpHost}:{settings.SmtpPort} {settings.SmtpTls}")}, password {passwordChange}; "
                    + $"webhook {(settings.WebhookUrl is null ? "off" : new Uri(settings.WebhookUrl).Host)}, secret {secretChange}");
                await db.SaveChangesAsync(cancellationToken);
                return TypedResults.Ok(Settings(settings));
            })
            .RequireAntiforgeryHeader()
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBodyBytes))
            .WithName("PutAlertSettings")
            .WithSummary("Admin only: sets where alerts are sent; a secret left out is kept, an empty one clears it; refused with 409 when it changed since it was loaded.")
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    /// <summary>The stored secret after a request: kept when left out, cleared when empty, replaced otherwise.</summary>
    private static string? Secret(string? value, IAlertSecrets secrets, string? stored, out string change)
    {
        if (value is null)
        {
            change = stored is null ? "none" : "kept";
            return stored;
        }
        if (value.Length == 0)
        {
            change = "cleared";
            return null;
        }
        change = "set";
        return secrets.Protect(value);
    }

    private static Dictionary<string, string[]> SettingsErrors(AlertSettingsRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.SmtpTls is not (EmailChannel.StartTls or EmailChannel.ImplicitTls))
        {
            errors["smtpTls"] = ["Choose STARTTLS (startTls) or implicit TLS (implicit); AdoPulse never sends mail in plain text."];
        }
        if (request.SmtpPort is < 1 or > 65535)
        {
            errors["smtpPort"] = ["Choose a port from 1 to 65535."];
        }
        if (Blank(request.SmtpHost) is { } host && (host.Length > 256 || host.Any(character => char.IsWhiteSpace(character) || character is '/' or ':')))
        {
            errors["smtpHost"] = ["Enter the mail server's host name only, such as mail.example.local."];
        }
        if (Blank(request.SmtpHost) is not null && !IsAddress(Blank(request.SmtpFrom)))
        {
            errors["smtpFrom"] = ["Enter the sender's email address."];
        }
        if (Blank(request.WebhookUrl) is { } url
            && (url.Length > 2048 || !Uri.TryCreate(url, UriKind.Absolute, out var parsed) || parsed.Scheme != Uri.UriSchemeHttps))
        {
            errors["webhookUrl"] = ["Enter an https URL; AdoPulse never sends alerts over plain http."];
        }
        if (Blank(request.TrustedCaBundlePath) is { } bundle)
        {
            try
            {
                _ = TlsValidation.FromBundle(bundle);
            }
            catch (AdoException error)
            {
                errors["trustedCaBundlePath"] = [error.Message];
            }
        }
        return errors;
    }

    private static AlertSettingsResponse Settings(AlertSettings? settings)
    {
        settings ??= new AlertSettings();
        return new AlertSettingsResponse(settings.Version.ToString(), settings.SmtpHost, settings.SmtpPort, settings.SmtpTls, settings.SmtpFrom,
            settings.SmtpUsername, settings.SmtpProtectedPassword is not null, settings.WebhookUrl, settings.WebhookProtectedSecret is not null,
            settings.TrustedCaBundlePath);
    }

    private static void MapTests(RouteGroupBuilder admin)
    {
        admin.MapPost("/test-email", async Task<Results<Ok<AlertTestResult>, ValidationProblem>> (
                TestEmailRequest request, HttpContext context, AdoPulseDbContext db, IEnumerable<IAlertChannel> channels, AuditWriter audit,
                CancellationToken cancellationToken) =>
            {
                var to = Blank(request.To);
                if (!IsAddress(to))
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["to"] = ["Enter the email address to send the test to."] });
                }
                var channel = channels.First(candidate => candidate.Name == EmailChannel.ChannelName);
                var result = await TestAsync(channel, db, [to!], "Email is not set up: enter the mail server, port, TLS mode, and sender first.",
                    $"The test email was sent to {to}.", cancellationToken);
                audit.Add(context.User.Identity?.Name ?? "unknown", context.Connection.RemoteIpAddress?.ToString(), "alert.testEmail", "alertSettings", null,
                    result.Succeeded ? "sent" : "failed");
                await db.SaveChangesAsync(cancellationToken);
                return TypedResults.Ok(result);
            })
            .RequireAntiforgeryHeader()
            .RequireRateLimiting(RateLimitingOptions.ConnectionTestPolicy)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBodyBytes))
            .WithName("TestAlertEmail")
            .WithSummary("Admin only: sends a test email through the configured relay and says whether it went through.");

        admin.MapPost("/test-webhook", async Task<Ok<AlertTestResult>> (
                HttpContext context, AdoPulseDbContext db, IEnumerable<IAlertChannel> channels, AuditWriter audit, CancellationToken cancellationToken) =>
            {
                var channel = channels.First(candidate => candidate.Name == WebhookChannel.ChannelName);
                var result = await TestAsync(channel, db, [], "The webhook is not set up: enter an https URL first.", "The test notification was delivered.",
                    cancellationToken);
                audit.Add(context.User.Identity?.Name ?? "unknown", context.Connection.RemoteIpAddress?.ToString(), "alert.testWebhook", "alertSettings", null,
                    result.Succeeded ? "delivered" : "failed");
                await db.SaveChangesAsync(cancellationToken);
                return TypedResults.Ok(result);
            })
            .RequireAntiforgeryHeader()
            .RequireRateLimiting(RateLimitingOptions.ConnectionTestPolicy)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBodyBytes))
            .WithName("TestAlertWebhook")
            .WithSummary("Admin only: posts a test notification to the configured webhook and says whether it was delivered.");
    }

    private static async Task<AlertTestResult> TestAsync(
        IAlertChannel channel, AdoPulseDbContext db, IReadOnlyList<string> recipients, string notSetUp, string delivered, CancellationToken cancellationToken)
    {
        var settings = await db.AlertSettings.AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? new AlertSettings();
        if (!channel.IsConfigured(settings))
        {
            return new AlertTestResult(false, notSetUp);
        }
        var test = new Alert
        {
            Condition = "test",
            SubjectKey = "",
            Subject = "Test",
            Summary = "This is a test notification from AdoPulse.",
            OpenedAt = DateTimeOffset.UtcNow,
        };
        try
        {
            await channel.SendAsync(new AlertMessage(AlertEngine.Opened, test, "AdoPulse", recipients), settings, cancellationToken);
            return new AlertTestResult(true, delivered);
        }
        catch (AlertDeliveryException error)
        {
            return new AlertTestResult(false, error.Message);
        }
    }
}
