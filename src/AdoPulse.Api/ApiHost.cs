using AdoPulse.Api.Audit;
using AdoPulse.Api.Auth;
using AdoPulse.Api.Auth.LocalAccounts;
using AdoPulse.Api.Connections;
using AdoPulse.Api.Database;
using AdoPulse.Api.Endpoints;
using AdoPulse.Api.Health;
using AdoPulse.Api.Security;

namespace AdoPulse.Api;

/// <summary>
/// The API's services and request pipeline, in one place. Program.cs uses it, and so do tests that
/// start the real host directly (startup-failure tests avoid WebApplicationFactory, whose deferred
/// host can report a disposed service provider instead of the startup error).
/// </summary>
public static class ApiHost
{
    public static void ConfigureServices(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;
        var configuration = builder.Configuration;

        // Hosted services start in this order: schema check, then seeding, then background jobs.
        services.AddAdoPulseDatabase(configuration);
        services.AddHostedService<DatabaseStartupCheck>();
        services.AddOptions<ConnectionSeedOptions>().Bind(configuration.GetSection(ConnectionSeedOptions.SectionName));
        services.AddHostedService<ConnectionSeeder>();
        services.AddHostedService<RetentionBackgroundService>();

        services.AddAdoPulseAuth(configuration, builder.Environment.IsDevelopment());
        services.AddAdoPulseRateLimiting(configuration);
        services.AddAdoPulseHealthChecks();
        services.AddAdoPulseDataProtection(configuration);
        services.AddScoped<AuditWriter>();
        services.AddScoped<ConnectionService>();
        services.AddOptions<AdoClientSettings>()
            .Bind(configuration.GetSection(AdoClientSettings.SectionName))
            .Validate(settings => settings.TimeoutSeconds is >= 1 and <= 600, "AzureDevOps:Client:TimeoutSeconds must be between 1 and 600.")
            .Validate(settings => settings.MaxResponseMegabytes is >= 1 and <= 256, "AzureDevOps:Client:MaxResponseMegabytes must be between 1 and 256.")
            .ValidateOnStart();
        services.AddSingleton<IAdoTransportProvider, DefaultAdoTransportProvider>();
        services.AddSingleton<AdoClients>();
        services.AddScoped<ConnectionTester>();
        // Errors are ProblemDetails; outside Development they carry no exception details.
        services.AddProblemDetails();
    }

    public static void ConfigurePipeline(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseSecurityHeaders(app.Environment);
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();
        app.UsePasswordChangeGate();

        app.MapHealthEndpoints();
        app.MapMeEndpoints();
        app.MapConnectionEndpoints();
        if (app.Configuration[$"{AuthOptions.SectionName}:{nameof(AuthOptions.Mode)}"] == AuthModes.LocalAccounts)
        {
            app.MapLocalAccountAuthEndpoints();
            app.MapUserEndpoints();
        }
    }
}
