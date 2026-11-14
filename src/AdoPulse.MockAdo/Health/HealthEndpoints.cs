namespace AdoPulse.MockAdo.Health;

public static class HealthEndpoints
{
    /// <summary>Anonymous liveness probe for container health checks. It returns no data.</summary>
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapHealthChecks("/healthz").AllowAnonymous();
        return app;
    }
}
