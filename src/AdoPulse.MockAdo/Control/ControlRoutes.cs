using System.Globalization;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Control;

/// <summary>
/// Mock-only control endpoints under /_mock, for tests and demos. They exist only in this
/// project (the real app never references it) and need the mock admin key.
/// </summary>
public static class ControlRoutes
{
    public const int MaxAdvanceSeconds = 7 * 24 * 60 * 60;

    public static IEndpointRouteBuilder MapControlRoutes(this IEndpointRouteBuilder app)
    {
        var control = app.MapGroup("/_mock").RequireAuthorization(MockAdminAuthenticationHandler.PolicyName);

        control.MapGet("/state", (SimulationEngine engine) => Summary(engine));

        control.MapPost("/reset", (SimulationEngine engine) =>
        {
            engine.Reset();
            return Summary(engine);
        });

        control.MapPost("/advance", (HttpRequest request, SimulationEngine engine) =>
        {
            if (!TryReadSeconds(request, out var seconds))
            {
                return Results.Problem(
                    detail: $"Pass seconds as a whole number from 1 to {MaxAdvanceSeconds.ToString(CultureInfo.InvariantCulture)}.",
                    statusCode: StatusCodes.Status400BadRequest);
            }
            engine.Advance(TimeSpan.FromSeconds(seconds));
            return Summary(engine);
        });

        control.MapPost("/scenario", (ScenarioRequest? request, SimulationEngine engine) =>
        {
            var name = request?.Name ?? "";
            if (!ScenarioCatalog.TryLoad(name, out var scenario))
            {
                return Results.Problem(
                    detail: $"Unknown scenario. Available: {string.Join(", ", ScenarioCatalog.Names)}.",
                    statusCode: StatusCodes.Status400BadRequest);
            }
            engine.Load(scenario);
            return Summary(engine);
        });

        return app;
    }

    private static IResult Summary(SimulationEngine engine) => Results.Json(MockStateSummary.From(engine.Current));

    private static bool TryReadSeconds(HttpRequest request, out int seconds)
    {
        seconds = 0;
        return request.Query.TryGetValue("seconds", out var values)
            && values.Count == 1
            && int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out seconds)
            && seconds is >= 1 and <= MaxAdvanceSeconds;
    }
}
