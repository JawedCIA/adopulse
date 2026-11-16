using System.Net;
using System.Text;
using AdoPulse.AzureDevOps.Http;
using AdoPulse.AzureDevOps.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>Criterion 2: how credentials go over the wire, and where they may go.</summary>
public sealed class TransportTests
{
    private static readonly Uri _base = new("https://ado.example.local/tfs/");

    private static AdoConnection Windows(string username = @"CONTOSO\svc-adopulse") => new()
    {
        BaseUrl = _base,
        AuthMode = AdoAuthMode.WindowsCredentials,
        Username = username,
        Secret = "example-domain-password",
    };

    [Fact]
    public async Task A_pat_is_sent_as_basic_with_an_empty_username()
    {
        var fake = new FakeAdo(() => FakeAdo.Projects(1));
        using var client = AdoClient.Create(new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "example-pat" }, transport: fake);

        await client.GetProjectsAsync("DefaultCollection", 100, TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(":example-pat")), Assert.Single(fake.AuthorizationHeaders));
    }

    [Theory]
    [InlineData(@"CONTOSO\svc-adopulse", "svc-adopulse", "CONTOSO")]
    [InlineData("svc-adopulse@contoso.local", "svc-adopulse@contoso.local", "")]
    public void Windows_credentials_are_offered_only_for_negotiate_and_ntlm_on_the_base_url(string username, string user, string domain)
    {
        using var handler = AdoTransport.Create(Windows(username), new AdoClientOptions());
        var cache = Assert.IsType<CredentialCache>(handler.Credentials);

        var negotiate = cache.GetCredential(new Uri(_base, "DefaultCollection/_apis/projects"), "Negotiate");
        Assert.NotNull(negotiate);
        Assert.Equal(user, negotiate.UserName);
        Assert.Equal(domain, negotiate.Domain);
        Assert.Equal("example-domain-password", negotiate.Password);
        Assert.NotNull(cache.GetCredential(_base, "NTLM"));
        Assert.Null(cache.GetCredential(_base, "Basic"));
        Assert.Null(cache.GetCredential(_base, "Digest"));
        Assert.Null(cache.GetCredential(new Uri("https://elsewhere.example.local/tfs/"), "Negotiate"));
        Assert.Null(cache.GetCredential(new Uri("http://ado.example.local/tfs/"), "Negotiate"));
        Assert.False(handler.PreAuthenticate);
    }

    [Fact]
    public void Integrated_offers_the_apps_own_identity_only_for_negotiate_and_ntlm_on_the_base_url()
    {
        using var handler = AdoTransport.Create(new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Integrated }, new AdoClientOptions());
        var cache = Assert.IsType<CredentialCache>(handler.Credentials);

        Assert.Same(CredentialCache.DefaultNetworkCredentials, cache.GetCredential(_base, "Negotiate"));
        Assert.Null(cache.GetCredential(_base, "Basic"));
        Assert.Null(cache.GetCredential(new Uri("https://elsewhere.example.local/"), "Negotiate"));
    }

    [Fact]
    public void A_pat_connection_offers_no_windows_credentials_and_nothing_follows_redirects()
    {
        using var handler = AdoTransport.Create(new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "example-pat" }, new AdoClientOptions());

        Assert.Null(handler.Credentials);
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
    }

    [Fact]
    public async Task A_windows_password_is_never_sent_to_a_server_that_asks_for_basic()
    {
        await using var server = await LocalServer.StartAsync(routes => routes.Map("/{**path}", (HttpContext context) =>
        {
            context.Response.Headers.WWWAuthenticate = "Basic realm=\"ado\"";
            return Results.StatusCode(401);
        }));
        using var client = AdoClient.Create(Windows() with { BaseUrl = server.Address });

        var error = await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.Equal(AdoErrorKind.AuthFailed, error.Kind);
        Assert.All(server.AuthorizationHeaders, Assert.Null);
    }

    [Fact]
    public async Task Redirects_are_not_followed_and_the_target_never_hears_from_the_client()
    {
        await using var target = await LocalServer.StartAsync(routes => routes.Map("/{**path}", () => Results.Ok()));
        await using var server = await LocalServer.StartAsync(routes => routes.Map("/{**path}", () =>
            Results.Redirect(new Uri(target.Address, "DefaultCollection/_apis/distributedtask/pools").ToString())));
        using var client = AdoClient.Create(new AdoConnection { BaseUrl = server.Address, AuthMode = AdoAuthMode.Pat, Secret = "example-pat" });

        var error = await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.Equal(AdoErrorKind.InvalidResponse, error.Kind);
        Assert.Contains("redirect", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(target.Paths);
    }
}
