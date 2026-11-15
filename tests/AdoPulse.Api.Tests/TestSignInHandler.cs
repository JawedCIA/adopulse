using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Tests;

/// <summary>
/// Test-only sign-in: X-Test-User names the user; X-Test-Groups lists groups separated by ';'.
/// Groups that look like SIDs become GroupSid claims, others Role claims, as Windows and LDAP report them.
/// No header means anonymous.
/// </summary>
public sealed class TestSignInHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string UserHeader = "X-Test-User";
    public const string GroupsHeader = "X-Test-Groups";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(UserHeader, out var user) || string.IsNullOrEmpty(user))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var claims = new List<Claim> { new(ClaimTypes.Name, user!) };
        foreach (var group in Request.Headers[GroupsHeader].ToString().Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            claims.Add(new Claim(group.StartsWith("S-1-", StringComparison.Ordinal) ? ClaimTypes.GroupSid : ClaimTypes.Role, group));
        }
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
