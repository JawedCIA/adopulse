using AdoPulse.MockAdo.Auth;
using AdoPulse.MockAdo.Control;
using AdoPulse.MockAdo.Health;
using AdoPulse.MockAdo.Protocol;
using AdoPulse.MockAdo.Routes;
using AdoPulse.MockAdo.Simulation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AdoPulse.MockAdo;

/// <summary>
/// The mock's services and request pipeline, in one place. Program.cs uses it, and so do tests that
/// start the real host directly (startup-failure tests avoid WebApplicationFactory, whose deferred
/// host can report a disposed service provider instead of the startup error).
/// </summary>
public static class MockHost
{
    public static void ConfigureServices(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;

        // F-075: the Docker demo hands the PAT and admin key over as secret files (one file per setting, `__` between
        // sections), so they are never in an environment variable.
        if (builder.Configuration["Secrets:Directory"] is { Length: > 0 } secrets)
        {
            if (!Directory.Exists(secrets))
            {
                throw new InvalidOperationException($"Secrets:Directory names a folder that does not exist ({secrets}).");
            }
            builder.Configuration.AddKeyPerFile(Path.GetFullPath(secrets), optional: false);
        }

        services.AddOptions<MockAdoOptions>()
            .Bind(builder.Configuration.GetSection(MockAdoOptions.SectionName))
            .ValidateDataAnnotations()
            // Two separate secrets keep the logins separate: the PAT must never open /_mock.
            .Validate(
                options => !string.Equals(options.Pat, options.AdminKey, StringComparison.Ordinal),
                "MockAdo:AdminKey must differ from MockAdo:Pat.")
            .Validate(
                options => ScenarioCatalog.Names.Contains(options.Scenario, StringComparer.OrdinalIgnoreCase),
                $"MockAdo:Scenario must be one of: {string.Join(", ", ScenarioCatalog.Names)}.")
            .ValidateOnStart();

        // Simulation: one engine per process, real time by default; tests swap in their own TimeProvider.
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(provider =>
        {
            var engine = new SimulationEngine(
                provider.GetRequiredService<TimeProvider>(), provider.GetServices<ISimulationStep>());
            engine.Load(ScenarioCatalog.Load(provider.GetRequiredService<IOptions<MockAdoOptions>>().Value.Scenario));
            return engine;
        });
        services.AddSingleton<SimulationTicker>();
        services.AddHostedService(provider => provider.GetRequiredService<SimulationTicker>());

        services.AddSingleton<PatValidator>();
        services.AddSingleton<CollectionFilter>();
        services.AddSingleton<ProjectFilter>();
        services.AddSingleton<ISimulationStep, AgentJobStep>();
        services.AddSingleton<ISimulationStep, BuildStep>();
        services.AddSingleton<ISimulationStep, WorkItemStep>();
        services.AddAuthentication(PatAuthenticationHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, PatAuthenticationHandler>(PatAuthenticationHandler.SchemeName, configureOptions: null)
            .AddScheme<AuthenticationSchemeOptions, MockAdminAuthenticationHandler>(MockAdminAuthenticationHandler.SchemeName, configureOptions: null);

        // Secure by default: every endpoint needs a valid PAT unless it explicitly allows anonymous (health only).
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(MockAdminAuthenticationHandler.PolicyName, policy => policy
                .AddAuthenticationSchemes(MockAdminAuthenticationHandler.SchemeName)
                .RequireAuthenticatedUser());

        services.ConfigureHttpJsonOptions(options => AdoJson.Configure(options.SerializerOptions));
        services.AddHealthChecks();
    }

    public static void ConfigurePipeline(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseExceptionHandler(new ExceptionHandlerOptions { ExceptionHandler = AdoExceptionHandler.HandleAsync });
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapHealthEndpoints();
        app.MapAdoRoutes();
        app.MapControlRoutes();
    }
}
