using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace AdoPulse.MockAdo.Auth;

/// <summary>
/// Basic authentication where the password is a PAT and the username is ignored, like ADO.
/// Anything else (no header, another scheme, bad encoding, wrong PAT) is a 401.
/// </summary>
public sealed class PatAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    PatValidator validator)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "AdoPat";

    // Open question in docs/MOCK-ADO.md: ADO Server also offers Negotiate, NTLM, and Bearer here.
    private const string Challenge = "Basic realm=\"AdoPulse.MockAdo\"";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? header = Request.Headers.Authorization;
        if (string.IsNullOrEmpty(header))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var password = ReadBasicPassword(header);
        if (password is null || !validator.IsValid(password))
        {
            // The message is logged by the framework; it never includes the presented value.
            return Task.FromResult(AuthenticateResult.Fail("Missing, malformed, or invalid personal access token."));
        }

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "pat-user")], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = Challenge;
        return Task.CompletedTask;
    }

    private static string? ReadBasicPassword(string header)
    {
        if (!AuthenticationHeaderValue.TryParse(header, out var value)
            || !string.Equals(value.Scheme, "Basic", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrEmpty(value.Parameter))
        {
            return null;
        }

        var buffer = new byte[value.Parameter.Length];
        if (!Convert.TryFromBase64String(value.Parameter, buffer, out var length))
        {
            return null;
        }

        var credentials = Encoding.UTF8.GetString(buffer, 0, length);
        var separator = credentials.IndexOf(':', StringComparison.Ordinal);
        return separator < 0 ? null : credentials[(separator + 1)..];
    }
}
