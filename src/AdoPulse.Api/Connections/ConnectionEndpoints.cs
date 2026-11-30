using AdoPulse.Api.Auth;
using AdoPulse.Api.Security;
using AdoPulse.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Connections;

/// <summary>
/// GET /api/connections (Viewer): id and name for the selector.
/// /api/admin/connections (Admin): full CRUD; changes need the antiforgery header; updates and deletes
/// need the version the caller loaded and answer 409 when someone else saved first. Bodies are capped at
/// <see cref="MaxRequestBodyBytes"/> (413 beyond).
/// </summary>
public static class ConnectionEndpoints
{
    /// <summary>Largest request body the admin endpoints read: a profile is well under 8 KB.</summary>
    public const int MaxRequestBodyBytes = 64 * 1024;

    private const string VersionRequired = "Send the version you loaded, so concurrent edits are detected.";

    public static IEndpointRouteBuilder MapConnectionEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/connections", async (AdoPulseDbContext db, CancellationToken cancellationToken) =>
            {
                var profiles = (await db.ConnectionProfiles.AsNoTracking().ToListAsync(cancellationToken))
                    .Select(profile => new ConnectionSummary(profile.Id, profile.Name, profile.Collections))
                    .ToList();
                return TypedResults.Ok(profiles.OrderBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase).ToList());
            })
            .RequireAuthorization(AppPolicies.Viewer)
            .WithName("ListConnections")
            .WithSummary("Connection ids and names, for the connection selector.");

        var admin = app.MapGroup("/api/admin/connections")
            .RequireAuthorization(AppPolicies.Admin)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBodyBytes));

        admin.MapGet("/", async (AdoPulseDbContext db, CancellationToken cancellationToken) =>
        {
            var profiles = await db.ConnectionProfiles.AsNoTracking().ToListAsync(cancellationToken);
            return TypedResults.Ok(profiles.OrderBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase).Select(ToResponse).ToList());
        })
            .WithSummary("All connection profiles, without their secrets.");

        admin.MapGet("/{id:guid}", async Task<Results<Ok<ConnectionResponse>, ProblemHttpResult>> (
            Guid id, AdoPulseDbContext db, CancellationToken cancellationToken) =>
        {
            var profile = await db.ConnectionProfiles.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
            return profile is null ? NotFound() : TypedResults.Ok(ToResponse(profile));
        })
            .WithSummary("One connection profile, without its secret.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        admin.MapPost("/", async Task<Results<Created<ConnectionResponse>, ValidationProblem, ProblemHttpResult>> (
                ConnectionRequest request, HttpContext context, ConnectionService service, CancellationToken cancellationToken) =>
            {
                var outcome = await service.CreateAsync(request, Actor(context), ClientIp(context), cancellationToken);
                return Respond(outcome, profile => TypedResults.Created($"/api/admin/connections/{profile.Id}", ToResponse(profile)));
            })
            .RequireAntiforgeryHeader()
            .WithSummary("Creates a connection profile; its secret is stored encrypted.");

        admin.MapPut("/{id:guid}", async Task<Results<Ok<ConnectionResponse>, ValidationProblem, ProblemHttpResult>> (
                Guid id, ConnectionRequest request, HttpContext context, ConnectionService service, CancellationToken cancellationToken) =>
            {
                var outcome = await service.UpdateAsync(id, request, Actor(context), ClientIp(context), cancellationToken);
                return Respond(outcome, profile => TypedResults.Ok(ToResponse(profile)));
            })
            .RequireAntiforgeryHeader()
            .WithSummary("Updates a connection profile; leave the secret empty to keep the saved one.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // Runs the capability probe now and saves the result. It reaches out to Azure DevOps, so it has
        // its own rate limit; a failed probe is a 200 whose body says what went wrong.
        admin.MapPost("/{id:guid}/test", async Task<Results<Ok<ConnectionTestResponse>, ProblemHttpResult>> (
                Guid id, ConnectionTester tester, CancellationToken cancellationToken) =>
            {
                var result = await tester.TestAsync(id, cancellationToken);
                return result is null ? NotFound() : TypedResults.Ok(result);
            })
            .RequireAntiforgeryHeader()
            .RequireRateLimiting(RateLimitingOptions.ConnectionTestPolicy)
            .WithSummary("Runs the capability probe now and saves what it found.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        admin.MapDelete("/{id:guid}", async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> (
                Guid id, Guid? version, HttpContext context, ConnectionService service, CancellationToken cancellationToken) =>
            {
                if (version is null)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["version"] = [VersionRequired] });
                }
                var outcome = await service.DeleteAsync(id, version.Value, Actor(context), ClientIp(context), cancellationToken);
                return Respond(outcome, _ => TypedResults.NoContent());
            })
            .RequireAntiforgeryHeader()
            .WithSummary("Deletes a connection profile.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    internal static ConnectionResponse ToResponse(ConnectionProfile profile) => new(
        profile.Id, profile.Name, profile.Kind, profile.BaseUrl, profile.Collections, profile.ApiVersion, profile.AuthMode,
        HasSecret: profile.ProtectedSecret is not null, profile.TrustedCaBundlePath, profile.Capabilities, profile.Version,
        profile.Username, profile.ProbedAt, profile.ProbeSummary,
        [.. profile.ProbeAreas.Select(area => new ProbeAreaResponse(area.Area, area.Status))]);

    private static Results<TSuccess, ValidationProblem, ProblemHttpResult> Respond<TSuccess>(
        ConnectionOutcome outcome, Func<ConnectionProfile, TSuccess> success)
        where TSuccess : IResult
    {
        if (outcome.Errors is { } errors)
        {
            return TypedResults.ValidationProblem(errors);
        }
        if (outcome.IsNotFound)
        {
            return NotFound();
        }
        if (outcome.IsConflict)
        {
            return TypedResults.Problem(
                title: "Changed by someone else",
                detail: "This connection was changed after you loaded it. Reload it and try again.",
                statusCode: StatusCodes.Status409Conflict);
        }
        return success(outcome.Profile!);
    }

    private static ProblemHttpResult NotFound() =>
        TypedResults.Problem(title: "Connection not found", statusCode: StatusCodes.Status404NotFound);

    private static string Actor(HttpContext context) => context.User.Identity?.Name ?? "unknown";

    private static string? ClientIp(HttpContext context) => context.Connection.RemoteIpAddress?.ToString();
}
