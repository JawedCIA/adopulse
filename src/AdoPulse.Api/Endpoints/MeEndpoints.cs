using AdoPulse.Api.Auth;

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
                return TypedResults.Ok(new CurrentUser(user.Identity?.Name ?? "", roles));
            })
            .RequireAuthorization(AppPolicies.Viewer)
            .WithName("GetCurrentUser");
        return app;
    }
}
