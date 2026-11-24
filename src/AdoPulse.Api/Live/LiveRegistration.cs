using AdoPulse.Api.Auth;
using AdoPulse.Api.Security;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Live;

/// <summary>Live updates over SignalR (F-026): the hub, its settings, and the watcher that feeds it.</summary>
public static class LiveRegistration
{
    public static IServiceCollection AddAdoPulseLive(this IServiceCollection services)
    {
        services.AddSignalR();
        services.AddOptions<LiveOptions>().BindConfiguration(LiveOptions.SectionName).ValidateOnStart();
        services.AddSingleton<IValidateOptions<LiveOptions>, LiveOptionsValidator>();
        services.AddHostedService<LiveChangeWatcher>();
        return services;
    }

    public static void MapLiveHub(this IEndpointRouteBuilder app)
    {
        app.MapHub<LiveHub>(LiveHub.Path, options =>
            {
                // A session that expires (local accounts) closes its hub connection; the client reconnects and is checked again.
                options.CloseOnAuthenticationExpiration = true;
            })
            .RequireAuthorization(AppPolicies.Viewer)
            .RequireHubAntiforgeryHeader();
    }
}
