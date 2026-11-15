using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Auth;

public static class AuthRegistration
{
    /// <summary>Authentication per Auth:Mode, role mapping, the three policies, and a fail-closed fallback policy.</summary>
    public static IServiceCollection AddAdoPulseAuth(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(AuthOptions.SectionName);
        services.AddOptions<AuthOptions>()
            .Bind(section)
            .PostConfigure(options =>
            {
                if (options.Mode == AuthModes.DevelopmentLocal)
                {
                    options.Roles.Viewer.Add(DevelopmentLocalAuthenticationHandler.DevelopmentGroup(AppRoles.Viewer));
                    options.Roles.Operator.Add(DevelopmentLocalAuthenticationHandler.DevelopmentGroup(AppRoles.Operator));
                    options.Roles.Admin.Add(DevelopmentLocalAuthenticationHandler.DevelopmentGroup(AppRoles.Admin));
                }
            })
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AuthOptions>, AuthOptionsValidator>();
        services.AddSingleton<IClaimsTransformation, RoleClaimsTransformation>();

        var mode = section[nameof(AuthOptions.Mode)];
        if (mode == AuthModes.DevelopmentLocal)
        {
            services.AddAuthentication(DevelopmentLocalAuthenticationHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, DevelopmentLocalAuthenticationHandler>(
                    DevelopmentLocalAuthenticationHandler.SchemeName, configureOptions: null);
        }
        else
        {
            // Negotiate is also the safe default while validation reports a bad mode.
            services.AddAuthentication(NegotiateDefaults.AuthenticationScheme).AddNegotiate();
        }

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(AppPolicies.Viewer, policy => policy.RequireAuthenticatedUser().RequireClaim(AppRoles.ClaimType, AppRoles.Viewer))
            .AddPolicy(AppPolicies.Operator, policy => policy.RequireAuthenticatedUser().RequireClaim(AppRoles.ClaimType, AppRoles.Operator))
            .AddPolicy(AppPolicies.Admin, policy => policy.RequireAuthenticatedUser().RequireClaim(AppRoles.ClaimType, AppRoles.Admin));
        return services;
    }
}
