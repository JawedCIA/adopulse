using AdoPulse.Api.Auth;
using AdoPulse.Api.Auth.LocalAccounts;

namespace AdoPulse.Api.Endpoints;

/// <summary>GET /api/me: who is signed in and which app roles they have (for showing and hiding UI).</summary>
public static class MeEndpoints
{
    public static IEndpointRouteBuilder MapMeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/me", (HttpContext context) =>
            {
                var user = context.User;
                var roles = AppRoles.All.Where(role => user.HasClaim(AppRoles.ClaimType, role)).ToList();
                var local = user.Identity?.AuthenticationType == SessionCookie.Scheme;
                return TypedResults.Ok(new CurrentUser(
                    user.Identity?.Name ?? "", roles, user.HasClaim(SessionCookie.MustChangePasswordClaim, "true"), CanSignOut: local));
            })
            .RequireAuthorization(AppPolicies.Viewer)
            .AllowDuringPasswordChange()
            .WithName("GetCurrentUser")
            .WithSummary("The signed-in user, their roles, and whether they must change their password or can sign out.");
        return app;
    }
}
