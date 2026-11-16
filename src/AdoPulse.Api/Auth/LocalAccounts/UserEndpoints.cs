using AdoPulse.Api.Security;
using AdoPulse.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Auth.LocalAccounts;

/// <summary>
/// /api/admin/users (Admin): manage local accounts. Changes need the antiforgery header and the
/// version the caller loaded (409 when stale). Mapped only in LocalAccounts mode.
/// </summary>
public static class UserEndpoints
{
    public const int MaxRequestBodyBytes = 16 * 1024;

    private const string VersionRequired = "Send the version you loaded, so concurrent edits are detected.";

    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder app)
    {
        var users = app.MapGroup("/api/admin/users")
            .RequireAuthorization(AppPolicies.Admin)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBodyBytes));

        users.MapGet("/", async (AdoPulseDbContext db, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var all = await db.Users.AsNoTracking().ToListAsync(cancellationToken);
            var now = time.GetUtcNow();
            return TypedResults.Ok(all.OrderBy(user => user.Username, StringComparer.OrdinalIgnoreCase)
                .Select(user => UserResponse.From(user, now)).ToList());
        })
            .WithSummary("All local accounts, without password hashes.");

        users.MapGet("/{id:guid}", async Task<Results<Ok<UserResponse>, ProblemHttpResult>> (
            Guid id, AdoPulseDbContext db, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
            return user is null ? NotFound() : TypedResults.Ok(UserResponse.From(user, time.GetUtcNow()));
        })
            .WithSummary("One local account.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        users.MapPost("/", async Task<Results<Created<UserResponse>, ValidationProblem, ProblemHttpResult>> (
                UserCreateRequest request, HttpContext context, LocalAccountService accounts, TimeProvider time,
                CancellationToken cancellationToken) =>
            {
                var outcome = await accounts.CreateAsync(request.Username, request.Role, request.Password,
                    mustChangePassword: true, Actor(context), AuthEndpoints.ClientIp(context), cancellationToken);
                return Respond(outcome, user => TypedResults.Created($"/api/admin/users/{user.Id}", UserResponse.From(user, time.GetUtcNow())));
            })
            .RequireAntiforgeryHeader()
            .WithSummary("Creates a local account that must change its password at first sign-in.");

        users.MapPut("/{id:guid}", async Task<Results<Ok<UserResponse>, ValidationProblem, ProblemHttpResult>> (
                Guid id, UserUpdateRequest request, HttpContext context, LocalAccountService accounts, TimeProvider time,
                CancellationToken cancellationToken) =>
            {
                var outcome = await accounts.UpdateAsync(id, request.Role, request.Enabled, request.Version,
                    SessionCookie.UserId(context.User), Actor(context), AuthEndpoints.ClientIp(context), cancellationToken);
                return Respond(outcome, user => TypedResults.Ok(UserResponse.From(user, time.GetUtcNow())));
            })
            .RequireAntiforgeryHeader()
            .WithSummary("Changes a local account's role or whether it is enabled.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        users.MapPost("/{id:guid}/password", async Task<Results<Ok<UserResponse>, ValidationProblem, ProblemHttpResult>> (
                Guid id, PasswordResetRequest request, HttpContext context, LocalAccountService accounts, TimeProvider time,
                CancellationToken cancellationToken) =>
            {
                var outcome = await accounts.ResetPasswordAsync(id, request.Password, request.Version,
                    Actor(context), AuthEndpoints.ClientIp(context), cancellationToken);
                return Respond(outcome, user => TypedResults.Ok(UserResponse.From(user, time.GetUtcNow())));
            })
            .RequireAntiforgeryHeader()
            .WithSummary("Sets a temporary password the user must change.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        users.MapDelete("/{id:guid}", async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> (
                Guid id, Guid? version, HttpContext context, LocalAccountService accounts, CancellationToken cancellationToken) =>
            {
                if (version is null)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["version"] = [VersionRequired] });
                }
                var outcome = await accounts.DeleteAsync(id, version.Value, SessionCookie.UserId(context.User),
                    Actor(context), AuthEndpoints.ClientIp(context), cancellationToken);
                return Respond(outcome, _ => TypedResults.NoContent());
            })
            .RequireAntiforgeryHeader()
            .WithSummary("Deletes a local account.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static Results<TSuccess, ValidationProblem, ProblemHttpResult> Respond<TSuccess>(
        UserOutcome outcome, Func<AppUser, TSuccess> success)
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
                detail: "This user was changed after you loaded it. Reload it and try again.",
                statusCode: StatusCodes.Status409Conflict);
        }
        if (outcome.Refusal is { } reason)
        {
            return TypedResults.Problem(title: "Not allowed", detail: reason, statusCode: StatusCodes.Status409Conflict);
        }
        return success(outcome.User!);
    }

    private static ProblemHttpResult NotFound() =>
        TypedResults.Problem(title: "User not found", statusCode: StatusCodes.Status404NotFound);

    private static string Actor(HttpContext context) => context.User.Identity?.Name ?? "unknown";
}
