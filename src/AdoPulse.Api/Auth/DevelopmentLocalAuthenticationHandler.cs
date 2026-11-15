using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Auth;

/// <summary>
/// Signs every request in as the configured development user, with the configured roles.
/// Only registered in DevelopmentLocal mode, which refuses to start outside Development.
/// </summary>
public sealed class DevelopmentLocalAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptionsMonitor<AuthOptions> authOptions,
    IHostEnvironment environment)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "DevelopmentLocal";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!environment.IsDevelopment())
        {
            // Defense in depth: startup validation already refuses this outside Development.
            return Task.FromResult(AuthenticateResult.Fail("DevelopmentLocal sign-in is disabled outside Development."));
        }

        var user = authOptions.CurrentValue.DevelopmentUser;
        var claims = new List<Claim> { new(ClaimTypes.Name, user.Name) };
        // Roles are expressed as groups named after the role, so the normal role mapping applies.
        claims.AddRange(user.Roles.Select(role => new Claim(ClaimTypes.Role, DevelopmentGroup(role))));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }

    /// <summary>The group the development user gets for a role; AuthRegistration maps it in DevelopmentLocal mode.</summary>
    public static string DevelopmentGroup(string role) => $"adopulse-development-{role}";
}
