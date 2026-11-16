using AdoPulse.Api.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace AdoPulse.Api.Auth.LocalAccounts;

/// <summary>
/// LocalAccounts sign-in, sign-out, and the user's own password change. Mapped only in that mode.
/// Sign-in is the one anonymous endpoint besides the health probes (docs/SECURITY.md).
/// </summary>
public static class AuthEndpoints
{
    public const string SignInRateLimitPolicy = "sign-in";

    /// <summary>A sign-in or password body is tiny; anything larger is refused before it is read.</summary>
    public const int MaxRequestBodyBytes = 4 * 1024;

    private const string Incorrect = "Username or password is incorrect.";

    public static IEndpointRouteBuilder MapLocalAccountAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/auth/sign-in", async Task<Results<NoContent, ProblemHttpResult>> (
                SignInRequest request, HttpContext context, LocalAccountService accounts, TimeProvider time,
                Microsoft.Extensions.Options.IOptions<LocalAccountOptions> options, CancellationToken cancellationToken) =>
            {
                var user = await accounts.SignInAsync(request.Username, request.Password, ClientIp(context), cancellationToken);
                if (user is null)
                {
                    // One answer for every failure, so it tells nothing about which accounts exist.
                    return TypedResults.Problem(title: "Sign-in failed", detail: Incorrect, statusCode: StatusCodes.Status401Unauthorized);
                }
                var expiry = time.GetUtcNow().AddHours(options.Value.AbsoluteLifetimeHours);
                await context.SignInAsync(SessionCookie.Scheme, SessionCookie.Principal(user), SessionCookie.Properties(expiry));
                return TypedResults.NoContent();
            })
            .AllowAnonymous()
            .RequireAntiforgeryHeader()
            .RequireRateLimiting(SignInRateLimitPolicy)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBodyBytes))
            .WithName("SignIn")
            .WithSummary("Signs in with a local account and sets the session cookie.")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        app.MapPost("/api/auth/sign-out", async (HttpContext context, LocalAccountService accounts, CancellationToken cancellationToken) =>
            {
                if (SessionCookie.UserId(context.User) is { } id)
                {
                    // A new stamp ends this session and the user's others, so a copied cookie stops working too.
                    await accounts.SignOutAsync(id, ClientIp(context), cancellationToken);
                }
                await context.SignOutAsync(SessionCookie.Scheme);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(AppPolicies.Viewer)
            .RequireAntiforgeryHeader()
            .AllowDuringPasswordChange()
            .WithName("SignOut")
            .WithSummary("Signs out, ending all of the user's sessions.");

        app.MapPost("/api/me/password", async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> (
                PasswordChangeRequest request, HttpContext context, LocalAccountService accounts, TimeProvider time,
                CancellationToken cancellationToken) =>
            {
                if (SessionCookie.UserId(context.User) is not { } id)
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, type: SessionCookie.SignInRequiredType);
                }
                var current = await context.AuthenticateAsync(SessionCookie.Scheme);
                var outcome = await accounts.ChangePasswordAsync(id, request.CurrentPassword, request.NewPassword, ClientIp(context), cancellationToken);
                if (outcome.Errors is { } errors)
                {
                    return TypedResults.ValidationProblem(errors);
                }
                if (outcome.User is not { } user)
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, type: SessionCookie.SignInRequiredType);
                }
                // The new stamp ended every session; this one continues with a fresh cookie and the same absolute expiry.
                var expiry = SessionCookie.AbsoluteExpiry(current.Properties) ?? time.GetUtcNow();
                await context.SignInAsync(SessionCookie.Scheme, SessionCookie.Principal(user), SessionCookie.Properties(expiry));
                return TypedResults.NoContent();
            })
            .RequireAuthorization(AppPolicies.Viewer)
            .RequireAntiforgeryHeader()
            .AllowDuringPasswordChange()
            // It checks a password, so it shares sign-in's small per-IP window.
            .RequireRateLimiting(SignInRateLimitPolicy)
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBodyBytes))
            .WithName("ChangeOwnPassword")
            .WithSummary("Changes the signed-in user's own password.")
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return app;
    }

    internal static string? ClientIp(HttpContext context) => context.Connection.RemoteIpAddress?.ToString();
}
