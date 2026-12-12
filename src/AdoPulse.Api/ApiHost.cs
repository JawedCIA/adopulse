using AdoPulse.Api.Audit;
using AdoPulse.Api.Auth;
using AdoPulse.Api.Auth.LocalAccounts;
using AdoPulse.Api.CollectorHosting;
using AdoPulse.Api.Connections;
using AdoPulse.Api.Database;
using AdoPulse.Api.Documentation;
using AdoPulse.Api.Endpoints;
using AdoPulse.Api.Health;
using AdoPulse.Api.Hosting;
using AdoPulse.Api.Insights;
using AdoPulse.Api.Live;
using AdoPulse.Api.Ops;
using AdoPulse.Api.Security;
using AdoPulse.Collector;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
        // F-075: Docker secrets, read before any setting is used.
        SecretFiles.AddTo(configuration);

        // Hosted services start in this order: schema check, then seeding, then background jobs.
        services.AddAdoPulseDatabase(configuration);
        services.AddHostedService<DatabaseStartupCheck>();
        services.AddOptions<ConnectionSeedOptions>().Bind(configuration.GetSection(ConnectionSeedOptions.SectionName));
        services.AddSingleton<SeededConnections>();
        services.TryAddSingleton(new SeededConnectionCheck.Settings());
        services.AddHostedService<ConnectionSeeder>();
        services.AddHostedService<SeededConnectionCheck>();
        services.AddHostedService<RetentionBackgroundService>();

        services.AddAdoPulseAuth(configuration, builder.Environment.IsDevelopment());
        services.AddAdoPulseRateLimiting(configuration);
        services.AddAdoPulseHealthChecks();
        services.AddAdoPulseDataProtection(configuration);
        services.AddScoped<AuditWriter>();
        services.AddScoped<ConnectionService>();
        AddAdoClients(services, configuration);
        services.AddScoped<ConnectionTester>();
        services.AddScoped<OpsQueries>();
        services.AddScoped<OverviewQueries>();
        services.AddScoped<InventoryQueries>();
        services.AddScoped<TimelineQueries>();
        services.AddScoped<AgentHistoryQueries>();
        services.AddOptions<AdoPulse.Api.Alerting.AlertingOptions>().BindConfiguration(AdoPulse.Api.Alerting.AlertingOptions.SectionName).ValidateOnStart();
        services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<AdoPulse.Api.Alerting.AlertingOptions>, AdoPulse.Api.Alerting.AlertingOptionsValidator>();
        services.AddScoped<AdoPulse.Api.Alerting.AlertFindings>();
        services.AddScoped<AdoPulse.Api.Alerting.AlertEngine>();
        services.AddSingleton<AdoPulse.Api.Alerting.IAlertSecrets, AdoPulse.Api.Alerting.AlertSecretProtector>();
        services.AddSingleton<AdoPulse.Api.Alerting.IAlertChannel, AdoPulse.Api.Alerting.EmailChannel>();
        services.AddSingleton<AdoPulse.Api.Alerting.IAlertChannel>(provider =>
            new AdoPulse.Api.Alerting.WebhookChannel(provider.GetRequiredService<AdoPulse.Api.Alerting.IAlertSecrets>(), TimeSpan.FromSeconds(10)));
        services.AddHostedService<AdoPulse.Api.Alerting.AlertingBackgroundService>();
        services.AddAdoPulseLive();
        services.AddAdoPulseWebApp();
        services.AddScoped<PipelineQueries>();
        services.AddScoped<FailureQueries>();
        services.AddScoped<TaskUsageQueries>();
        services.AddScoped<ActiveDeploymentQueries>();
        services.AddScoped<WallQueries>();
        services.AddScoped<AdoPulse.Api.Insights.WorkItemQueries>();
        services.AddScoped<AdoPulse.Api.Insights.TestQueries>();
        services.AddScoped<AdoPulse.Api.Insights.PullRequestQueries>();
        services.AddScoped<AdoPulse.Api.Insights.AttachmentQueries>();
        services.AddScoped<AdoPulse.Api.Platform.PlatformQueries>();
        services.AddScoped<AdoPulse.Api.Usage.UsageQueries>();
        services.AddMemoryCache();
        services.AddScoped<AdoPulse.Api.Access.AccessQueries>();
        services.AddScoped<AdoPulse.Api.Trends.TrendsQueries>();
        services.AddScoped<AdoPulse.Api.Environments.EnvironmentsQueries>();
        services.AddOptions<ResponseCompressionSettings>()
            .Bind(configuration.GetSection(ResponseCompressionSettings.SectionName))
            .Validate(settings => settings.MinimumBytes >= 0, "ResponseCompression:MinimumBytes must be 0 or more.")
            .ValidateOnStart();

        // The collector runs here only in InProcess mode (the default); otherwise the status API still works.
        var collectorMode = configuration[$"{CollectorOptions.SectionName}:{nameof(CollectorOptions.Mode)}"] ?? CollectorModes.InProcess;
        services.AddAdoPulseCollector(configuration, runInBackground: collectorMode == CollectorModes.InProcess);
        // Errors are ProblemDetails; outside Development they carry no exception details.
        services.AddProblemDetails();
        // Numbers are numbers: the web defaults would also accept "42" as a string, which nothing needs (F-024).
        services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict);
        // F-024: the API's OpenAPI description, written at build time to openapi/v1.json.
        services.AddOpenApi(OpenApiConventions.Configure);
    }

    /// <summary>Clients for Azure DevOps with their limits, the per-profile circuit breakers, and the collector's client factory.</summary>
    public static void AddAdoClients(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddOptions<AdoClientSettings>()
            .Bind(configuration.GetSection(AdoClientSettings.SectionName))
            .Validate(settings => settings.TimeoutSeconds is >= 1 and <= 600, "AzureDevOps:Client:TimeoutSeconds must be between 1 and 600.")
            .Validate(settings => settings.MaxResponseMegabytes is >= 1 and <= 256, "AzureDevOps:Client:MaxResponseMegabytes must be between 1 and 256.")
            .ValidateOnStart();
        services.AddSingleton<IAdoTransportProvider, DefaultAdoTransportProvider>();
        services.AddSingleton<AdoClients>();
        services.AddSingleton<IAdoClientFactory, CollectorClientFactory>();
    }

    public static void ConfigurePipeline(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseSecurityHeaders(app.Environment);
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        // The web app's files (F-064): before authentication, as they hold no data and the sign-in page needs them.
        app.UseAdoPulseWebApp();
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();
        // ETags and compression for the read-only dashboard endpoints only (Ops, F-024; Insights, F-040; Platform, F-051; Usage, F-050), after authorization.
        app.UseWhen(
            context => context.Request.Path.StartsWithSegments("/api/ops", StringComparison.OrdinalIgnoreCase)
                || context.Request.Path.StartsWithSegments("/api/insights", StringComparison.OrdinalIgnoreCase)
                || context.Request.Path.StartsWithSegments("/api/platform", StringComparison.OrdinalIgnoreCase)
                || context.Request.Path.StartsWithSegments("/api/usage", StringComparison.OrdinalIgnoreCase),
            ops => ops.UseMiddleware<OpsResponseMiddleware>());
        app.UsePasswordChangeGate();

        app.MapHealthEndpoints();
        app.MapMeEndpoints();
        app.MapConnectionEndpoints();
        app.MapCollectorEndpoints();
        app.MapOpsEndpoints();
        app.MapInsightsEndpoints();
        AdoPulse.Api.Platform.PlatformEndpoints.MapPlatformEndpoints(app);
        AdoPulse.Api.Usage.UsageEndpoints.MapUsageEndpoints(app);
        AdoPulse.Api.Access.AccessEndpoints.MapAccessEndpoints(app);
        AdoPulse.Api.Trends.TrendsEndpoints.MapTrendsEndpoints(app);
        AdoPulse.Api.Environments.EnvironmentsEndpoints.MapEnvironmentsEndpoints(app);
        AdoPulse.Api.Environments.TierEndpoints.MapTierEndpoints(app);
        AdoPulse.Api.Alerting.AlertEndpoints.MapAlertEndpoints(app);
        app.MapInventorySettingsEndpoints();
        app.MapLiveHub();
        if (app.Environment.IsDevelopment())
        {
            // Served for reference in Development only, and only to signed-in users; never in production.
            app.MapOpenApi().RequireAuthorization(AppPolicies.Viewer);
        }
        if (app.Configuration[$"{AuthOptions.SectionName}:{nameof(AuthOptions.Mode)}"] == AuthModes.LocalAccounts)
        {
            app.MapLocalAccountAuthEndpoints();
            app.MapUserEndpoints();
        }
        // Last: app routes the endpoints above do not answer fall back to the web app (F-064).
        app.MapAdoPulseWebApp();
    }
}
