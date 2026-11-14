using System.Security.Claims;
using System.Text.Encodings.Web;
using AdoPulse.MockAdo.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace AdoPulse.MockAdo.Control;

/// <summary>
/// Authenticates the /_mock control endpoints with the mock admin key header. Separate from PAT
/// auth on purpose: a PAT never opens control endpoints, and the admin key never opens ADO routes.
/// </summary>
public sealed class MockAdminAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<MockAdoOptions> mockOptions)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "MockAdmin";
    public const string PolicyName = "MockAdmin";
    public const string HeaderName = "X-Mock-Admin-Key";

    private readonly SecretComparer _adminKey = new(mockOptions.Value.AdminKey);

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(HeaderName, out var presented) || presented.Count != 1)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!_adminKey.Matches(presented[0]))
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid mock admin key."));
        }

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "mock-admin")], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }
}
