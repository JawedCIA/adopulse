using System.Net;
using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>Criterion 7: typed errors whose text never carries a secret, a header, or a response body.</summary>
public sealed class ErrorTests
{
    private const string Pat = "sentinel-pat-value-4b7e";
    private const string Password = "sentinel-password-value-9f3a";
    private const string Body = "sentinel-body-text-1c2d";

    public static TheoryData<HttpStatusCode, AdoErrorKind> Statuses => new()
    {
        { HttpStatusCode.BadRequest, AdoErrorKind.InvalidResponse },
        { HttpStatusCode.Unauthorized, AdoErrorKind.AuthFailed },
        { HttpStatusCode.Forbidden, AdoErrorKind.Forbidden },
        { HttpStatusCode.NotFound, AdoErrorKind.NotFound },
        { HttpStatusCode.TooManyRequests, AdoErrorKind.RateLimited },
        { HttpStatusCode.InternalServerError, AdoErrorKind.Unavailable },
        { HttpStatusCode.ServiceUnavailable, AdoErrorKind.Unavailable },
    };

    [Theory]
    [MemberData(nameof(Statuses))]
    public async Task Each_status_maps_to_a_kind_and_the_text_holds_no_secret_or_body(HttpStatusCode status, AdoErrorKind kind)
    {
        var fake = new FakeAdo(() =>
        {
            var response = FakeAdo.Json($"{{\"message\":\"{Body} {Pat}\"}}", status);
            response.Headers.Add("X-Echo", Pat);
            return response;
        });
        var connection = new AdoConnection
        {
            BaseUrl = new Uri("https://ado.example.local/"),
            AuthMode = AdoAuthMode.Pat,
            Secret = Pat,
        };
        using var client = AdoClient.Create(connection, transport: fake, hooks: new AdoClientHooks { Delay = (_, _) => Task.CompletedTask });

        var error = await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.Equal(kind, error.Kind);
        Assert.Equal(status, error.StatusCode);
        foreach (var text in new[] { error.Message, error.ToString() })
        {
            Assert.DoesNotContain(Pat, text, StringComparison.Ordinal);
            Assert.DoesNotContain(Body, text, StringComparison.Ordinal);
            Assert.DoesNotContain("Authorization", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void A_connection_never_prints_its_secret()
    {
        var connection = new AdoConnection
        {
            BaseUrl = new Uri("https://ado.example.local/"),
            AuthMode = AdoAuthMode.WindowsCredentials,
            Username = @"CONTOSO\svc",
            Secret = Password,
        };

        Assert.DoesNotContain(Password, connection.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Password, (connection with { Username = @"CONTOSO\other" }).ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_network_failure_is_unavailable_without_the_inner_details()
    {
        var fake = new FakeAdo((_, _) => throw new HttpRequestException($"socket closed by {Pat}"));
        using var client = AdoClient.Create(
            new AdoConnection { BaseUrl = new Uri("https://ado.example.local/"), AuthMode = AdoAuthMode.Pat, Secret = Pat },
            transport: fake, hooks: new AdoClientHooks { Delay = (_, _) => Task.CompletedTask });

        var error = await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.Equal(AdoErrorKind.Unavailable, error.Kind);
        Assert.DoesNotContain(Pat, error.ToString(), StringComparison.Ordinal);
    }
}
