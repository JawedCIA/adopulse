using AdoPulse.Api.Auth;
using AdoPulse.Collector;

namespace AdoPulse.Api.CollectorHosting;

/// <summary>GET /api/collector/status (Viewer): freshness and lag per profile, collection, and job.</summary>
public static class CollectorEndpoints
{
    public static IEndpointRouteBuilder MapCollectorEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/collector/status", async (CollectorStatusQuery query, CancellationToken cancellationToken) =>
                TypedResults.Ok(await query.GetAsync(cancellationToken)))
            .RequireAuthorization(AppPolicies.Viewer)
            .WithName("GetCollectorStatus")
            .WithSummary("Collection freshness and lag per profile, collection, and job.");
        return app;
    }
}
