using System.Globalization;
using System.Net.Mail;
using AdoPulse.Api.Audit;
using AdoPulse.Api.Auth;
using AdoPulse.Api.Ops;
using AdoPulse.Api.Security;
using AdoPulse.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Alerting;

/// <summary>Alerting (F-061): the list and acknowledging for everyone allowed; the rules, destinations, and tests for Admins.</summary>
public static partial class AlertEndpoints
{
    public const long MaxRequestBodyBytes = 64 * 1024;

    private static readonly string[] _states = ["all", "open", "acknowledged", "resolved"];

    public static IEndpointRouteBuilder MapAlertEndpoints(this IEndpointRouteBuilder app)
    {
        var alerts = app.MapGroup("/api/alerts").WithTags("Alerts");

        alerts.MapGet("", async Task<Results<Ok<AlertsResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? state, int? days, AdoPulseDbContext db, TimeProvider time, CancellationToken cancellationToken) =>
            {
                state ??= "all";
                var window = days ?? 7;
                if (!_states.Contains(state))
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["state"] = ["Choose a state: all, open, acknowledged, or resolved."] });
                }
                if (window is < 1 or > 90)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["days"] = ["Choose from 1 to 90 days."] });
                }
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
                var now = time.GetUtcNow();
                var since = now.AddDays(-window);
                var rows = (await db.Alerts.AsNoTracking()
                    .Where(alert => alert.ProfileId == profile.Id && (alert.ResolvedAt == null || alert.ResolvedAt >= since))
                    .ToListAsync(cancellationToken)).Select(Item).ToList();
                var items = rows
                    .Where(item => state == "all" || item.State == state)
                    .OrderBy(item => Array.IndexOf(_states, item.State)).ThenByDescending(item => item.OpenedAt)
                    .ToList();
                var dayAgo = now.AddDays(-1);
                var dropped = await db.AlertNotifications.AsNoTracking()
                    .CountAsync(notification => notification.Outcome == "dropped" && notification.At >= dayAgo
                        && db.Alerts.Any(alert => alert.Id == notification.AlertId && alert.ProfileId == profile.Id), cancellationToken);
                return TypedResults.Ok(new AlertsResponse(profile.Id, window, rows.Count(item => item.State == "open"),
                    rows.Count(item => item.State == "acknowledged"), dropped, items));
            })
            .RequireAuthorization(AppPolicies.Viewer)
            .WithName("GetAlerts")
            .WithSummary("Open, acknowledged, and recently resolved alerts of a connection, with how many are open and how many notifications were dropped in the last day.");

        alerts.MapPost("/{id:long}/acknowledge", async Task<Results<Ok<AlertItem>, ValidationProblem, ProblemHttpResult>> (
                long id, string? connectionId, AcknowledgeRequest request, HttpContext context, AdoPulseDbContext db, AuditWriter audit, TimeProvider time,
                CancellationToken cancellationToken) =>
            {
                if (request.Note is { Length: > 500 })
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["note"] = ["Keep the note under 500 characters."] });
                }
                var target = await OpsEndpoints.ResolveAsync(db, connectionId, null, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                var alert = await db.Alerts.SingleOrDefaultAsync(candidate => candidate.Id == id && candidate.ProfileId == target.Profile!.Id, cancellationToken);
                if (alert is null)
                {
                    return TypedResults.Problem(title: "No such alert", statusCode: StatusCodes.Status404NotFound);
                }
                if (alert.ResolvedAt is not null || alert.AcknowledgedAt is not null)
                {
                    return TypedResults.Problem(title: alert.ResolvedAt is not null ? "Already resolved" : "Already acknowledged",
                        detail: "Only an open alert can be acknowledged. Reload to see its state.", statusCode: StatusCodes.Status409Conflict);
                }
                var actor = context.User.Identity?.Name ?? "unknown";
                alert.AcknowledgedAt = time.GetUtcNow();
                alert.AcknowledgedBy = Cut(actor, 256);
                alert.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
                audit.Add(actor, context.Connection.RemoteIpAddress?.ToString(), "alert.acknowledge", "alert", alert.Id.ToString(CultureInfo.InvariantCulture),
                    $"{alert.Condition}: {alert.Subject}");
                await db.SaveChangesAsync(cancellationToken);
                return TypedResults.Ok(Item(alert));
            })
            .RequireAuthorization(AppPolicies.Operator)
            .RequireAntiforgeryHeader()
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBodyBytes))
            .WithName("AcknowledgeAlert")
            .WithSummary("Operators and Admins acknowledge an open alert, with an optional note.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        var admin = app.MapGroup("/api/admin/alerts").RequireAuthorization(AppPolicies.Admin).WithTags("Alerts");
        MapRules(admin);
        MapSettings(admin);
        MapTests(admin);
        return app;
    }

    private static AlertItem Item(Alert alert) => new(alert.Id, alert.Condition, AlertLabels.Of(alert.Condition), alert.Subject, alert.Summary,
        alert.ResolvedAt is not null ? "resolved" : alert.AcknowledgedAt is not null ? "acknowledged" : "open",
        alert.OpenedAt, alert.ResolvedAt, alert.AcknowledgedAt, alert.AcknowledgedBy, alert.Note);

    private static string Cut(string value, int length) => value.Length <= length ? value : value[..length];

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsAddress(string? value) =>
        value is not null && !value.Contains('<', StringComparison.Ordinal) && MailAddress.TryCreate(value, out var parsed) && parsed.Address == value;
}
