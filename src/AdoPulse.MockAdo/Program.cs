using AdoPulse.MockAdo;
using AdoPulse.MockAdo.Auth;
using AdoPulse.MockAdo.Health;
using AdoPulse.MockAdo.Protocol;
using AdoPulse.MockAdo.Routes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<MockAdoOptions>()
    .Bind(builder.Configuration.GetSection(MockAdoOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddSingleton<PatValidator>();
builder.Services.AddSingleton<CollectionFilter>();
builder.Services.AddAuthentication(PatAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, PatAuthenticationHandler>(PatAuthenticationHandler.SchemeName, configureOptions: null);

// Secure by default: every endpoint needs a valid PAT unless it explicitly allows anonymous (health only).
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

builder.Services.ConfigureHttpJsonOptions(options => AdoJson.Configure(options.SerializerOptions));
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseExceptionHandler(new ExceptionHandlerOptions { ExceptionHandler = AdoExceptionHandler.HandleAsync });
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthEndpoints();
app.MapAdoRoutes();

app.Run();

/// <summary>Entry point, public so integration tests can host the mock with WebApplicationFactory.</summary>
public partial class Program;
