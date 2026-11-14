using AdoPulse.MockAdo;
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

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<MockAdoOptions>()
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
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddSingleton(services =>
{
    var engine = new SimulationEngine(
        services.GetRequiredService<TimeProvider>(), services.GetServices<ISimulationStep>());
    engine.Load(ScenarioCatalog.Load(services.GetRequiredService<IOptions<MockAdoOptions>>().Value.Scenario));
    return engine;
});
builder.Services.AddSingleton<SimulationTicker>();
builder.Services.AddHostedService(services => services.GetRequiredService<SimulationTicker>());

builder.Services.AddSingleton<PatValidator>();
builder.Services.AddSingleton<CollectionFilter>();
builder.Services.AddSingleton<ProjectFilter>();
builder.Services.AddSingleton<ISimulationStep, AgentJobStep>();
builder.Services.AddAuthentication(PatAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, PatAuthenticationHandler>(PatAuthenticationHandler.SchemeName, configureOptions: null)
    .AddScheme<AuthenticationSchemeOptions, MockAdminAuthenticationHandler>(MockAdminAuthenticationHandler.SchemeName, configureOptions: null);

// Secure by default: every endpoint needs a valid PAT unless it explicitly allows anonymous (health only).
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
    .AddPolicy(MockAdminAuthenticationHandler.PolicyName, policy => policy
        .AddAuthenticationSchemes(MockAdminAuthenticationHandler.SchemeName)
        .RequireAuthenticatedUser());

builder.Services.ConfigureHttpJsonOptions(options => AdoJson.Configure(options.SerializerOptions));
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseExceptionHandler(new ExceptionHandlerOptions { ExceptionHandler = AdoExceptionHandler.HandleAsync });
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthEndpoints();
app.MapAdoRoutes();
app.MapControlRoutes();

app.Run();

/// <summary>Entry point, public so integration tests can host the mock with WebApplicationFactory.</summary>
public partial class Program;
