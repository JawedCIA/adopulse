using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AdoPulse.Api.Tests.Security;

[Trait("Category", "Integration")]
public sealed class SecurityHeadersTests
{
    private const string Csp =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; " +
        "font-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";

    public static TheoryData<string, bool, HttpStatusCode> Responses => new()
    {
        { "/api/me", true, HttpStatusCode.OK },
        { "/api/me", false, HttpStatusCode.Unauthorized },
        { "/no-such-page", true, HttpStatusCode.NotFound },
        { ApiFactory.ThrowPath, true, HttpStatusCode.InternalServerError },
        { "/health/live", false, HttpStatusCode.OK },
    };

    [Theory]
    [MemberData(nameof(Responses))]
    public async Task Every_response_carries_the_security_headers(string path, bool signedIn, HttpStatusCode status)
    {
        using var api = new TestApi();
        using var client = signedIn ? api.Factory.CreateClientAs("alice", "CONTOSO\\AdoPulse-Viewers") : api.Factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(Csp, Header(response, "Content-Security-Policy"));
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        Assert.Equal("no-referrer", Header(response, "Referrer-Policy"));
        Assert.Equal("camera=(), microphone=(), geolocation=()", Header(response, "Permissions-Policy"));
    }

    [Theory]
    [InlineData("Production", true)]
    [InlineData("Development", false)]
    public async Task Hsts_is_sent_over_https_only_outside_development(string environment, bool expected)
    {
        using var api = new TestApi(environment: environment);
        using var client = api.Factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(expected, response.Headers.Contains("Strict-Transport-Security"));
        if (expected)
        {
            Assert.Equal("max-age=31536000; includeSubDomains", Header(response, "Strict-Transport-Security"));
        }
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join(", ", values)
        : response.Content.Headers.TryGetValues(name, out var contentValues) ? string.Join(", ", contentValues)
        : null;
}
