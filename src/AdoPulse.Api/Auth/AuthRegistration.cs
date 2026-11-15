using AdoPulse.Api.Auth.LocalAccounts;
using AdoPulse.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Auth;

public static class AuthRegistration
{
    /// <summary>Authentication per Auth:Mode, role mapping, the three policies, and a fail-closed fallback policy.</summary>
    public static IServiceCollection AddAdoPulseAuth(this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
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

        // Local account services are registered in every mode: create-admin works before the switch.
        services.AddLocalAccounts(configuration);

        var mode = section[nameof(AuthOptions.Mode)];
        if (mode == AuthModes.LocalAccounts)
        {
            var settings = configuration.GetSection(LocalAccountOptions.SectionName).Get<LocalAccountOptions>() ?? new LocalAccountOptions();
            services.AddAuthentication(SessionCookie.Scheme)
                .AddCookie(SessionCookie.Scheme, options => SessionCookie.Configure(options, settings, isDevelopment));
            services.AddOptions<CookieAuthenticationOptions>(SessionCookie.Scheme)
                .Configure<TimeProvider>((options, time) => options.TimeProvider = time);
        }
        else if (mode == AuthModes.DevelopmentLocal)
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

    /// <summary>Password hashing and rules, and the account service, for the API and the create-admin command.</summary>
    public static IServiceCollection AddLocalAccounts(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<LocalAccountOptions>()
            .Bind(configuration.GetSection(LocalAccountOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<LocalAccountOptions>, LocalAccountOptionsValidator>();
        services.AddSingleton<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
        services.AddSingleton<DummyPasswordHash>();
        services.AddSingleton(provider => PasswordPolicy.Create(provider.GetRequiredService<IOptions<LocalAccountOptions>>().Value));
        services.AddScoped<LocalAccountService>();
        return services;
    }
}
