using AdoPulse.Api.Auth;
using AdoPulse.Api.Ops;
using AdoPulse.Api.Security;
using AdoPulse.AzureDevOps;
using AdoPulse.Data;
using Microsoft.AspNetCore.Http.HttpResults;

namespace AdoPulse.Api.Access;

/// <summary>Who has access (F-052): Admins only, read live from Azure DevOps, with its own rate limit per user.</summary>
public static partial class AccessEndpoints
{
    public const string NotPermittedType = "urn:adopulse:problem:ado-not-permitted";
    public const string CredentialsRefusedType = "urn:adopulse:problem:ado-credentials-refused";
    public const string UnavailableType = "urn:adopulse:problem:ado-unavailable";

    public static IEndpointRouteBuilder MapAccessEndpoints(this IEndpointRouteBuilder app)
    {
        var access = app.MapGroup("/api/admin/access")
            .RequireAuthorization(AppPolicies.Admin)
            .RequireRateLimiting(RateLimitingOptions.AccessPolicy)
            .WithTags("Access");

        access.MapGet("/projects", async Task<Results<Ok<AccessProjectsResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, AdoPulseDbContext db, AccessQueries queries, ILoggerFactory loggers, CancellationToken cancellationToken) =>
            {
                var target = await OpsEndpoints.ResolveAsync(db, connectionId, collection, requireOne: false, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                try
                {
                    return TypedResults.Ok(await queries.ProjectsAsync(target.Profile!, target.Collections[0], cancellationToken));
                }
                catch (AdoException error)
                {
                    return Problem(error, loggers, "listing projects");
                }
            })
            .WithName("GetAccessProjects")
            .WithSummary("Admin only, read live: the connection's collections, and the projects of the chosen one (the first when none is named), for the Access page's pickers.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        access.MapGet("/project", async Task<Results<Ok<ProjectAccessResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? project,
                AdoPulseDbContext db, AccessQueries queries, ILoggerFactory loggers, CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(project))
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["project"] = ["Choose a project."] });
                }
                var target = await OpsEndpoints.ResolveAsync(db, connectionId, collection, requireOne: true, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                try
                {
                    var answer = await queries.ProjectAsync(target.Profile!, target.Collections[0], project.Trim(), cancellationToken);
                    return answer is null
                        ? TypedResults.Problem(title: "Project not found", detail: "No project of that name in this collection.", statusCode: StatusCodes.Status404NotFound)
                        : TypedResults.Ok(answer);
                }
                catch (AdoException error)
                {
                    return Problem(error, loggers, "reading a project's access");
                }
            })
            .WithName("GetProjectAccess")
            .WithSummary("Admin only, read live: a project's groups with their members (users, Azure DevOps groups, and AD groups) and how many people each holds, and its teams.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        access.MapGet("/person", async Task<Results<Ok<PersonAccessResponse>, ValidationProblem, ProblemHttpResult>> (
                string? connectionId, string? collection, string? search, string? id,
                AdoPulseDbContext db, AccessQueries queries, ILoggerFactory loggers, CancellationToken cancellationToken) =>
            {
                Guid identity = default;
                if (id is not null && !Guid.TryParse(id, out identity))
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["id"] = ["Use an identity id from a search."] });
                }
                // * is a wildcard: it is removed and the rest sent, as Learn documents no wildcard for the search.
                var text = search?.Replace("*", "", StringComparison.Ordinal).Trim() ?? "";
                if (id is null && text.Length == 0)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["search"] = ["Type a name, an account, or an email address (more than a *)."] });
                }
                var target = await OpsEndpoints.ResolveAsync(db, connectionId, collection, requireOne: true, cancellationToken);
                if (target.Invalid is { } invalid)
                {
                    return invalid;
                }
                if (target.Missing is { } missing)
                {
                    return missing;
                }
                try
                {
                    if (id is null)
                    {
                        return TypedResults.Ok(await queries.SearchAsync(target.Profile!, target.Collections[0], text, cancellationToken));
                    }
                    var answer = await queries.PersonAsync(target.Profile!, target.Collections[0], identity, cancellationToken);
                    return answer is null
                        ? TypedResults.Problem(title: "Not found", detail: "No person or group with that id.", statusCode: StatusCodes.Status404NotFound)
                        : TypedResults.Ok(answer);
                }
                catch (AdoException error)
                {
                    return Problem(error, loggers, id is null ? "searching people" : "reading a person's access");
                }
            })
            .WithName("GetPersonAccess")
            .WithSummary("Admin only, read live: people and AD groups matching a search (at most 20), or, with id, every project one of them reaches, the kind of access, and the groups in between.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    /// <summary>
    /// A failed read from Azure DevOps, in plain words; the server's own message is never passed on. The cause (the
    /// step, the kind, the status, and the client's own message, which holds no secret, header, or response body) is
    /// logged, so whoever runs the server can tell a refused request from a timeout or a response too large.
    /// </summary>
    private static ProblemHttpResult Problem(AdoException error, ILoggerFactory loggers, string step)
    {
        LogReadFailed(loggers.CreateLogger(typeof(AccessEndpoints)), step, error.Kind, (int?)error.StatusCode, error.Message);
        return Problem(error);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Access could not read Azure DevOps while {Step}: {Kind}, status {Status}. {Detail}")]
    private static partial void LogReadFailed(ILogger logger, string step, AdoErrorKind kind, int? status, string detail);

    private static ProblemHttpResult Problem(AdoException error) => error.Kind switch
    {
        AdoErrorKind.AuthFailed => TypedResults.Problem(
            title: "Credentials refused",
            detail: "Azure DevOps refused this connection's credentials. Run Test connection in Settings, and enter the token or password again if it has expired.",
            statusCode: StatusCodes.Status403Forbidden,
            type: CredentialsRefusedType),
        AdoErrorKind.Forbidden => TypedResults.Problem(
            title: "Not permitted",
            detail: "This connection's account is not allowed to read identities and groups in Azure DevOps. Give it permission to view identities, or use an account that has it.",
            statusCode: StatusCodes.Status403Forbidden,
            type: NotPermittedType),
        _ => TypedResults.Problem(
            title: "Azure DevOps could not be read",
            detail: "Azure DevOps did not answer as expected. Try again in a moment.",
            statusCode: StatusCodes.Status502BadGateway,
            type: UnavailableType),
    };
}
