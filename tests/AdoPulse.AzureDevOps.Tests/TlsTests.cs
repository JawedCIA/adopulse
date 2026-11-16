using AdoPulse.AzureDevOps.Http;
using AdoPulse.AzureDevOps.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>Criterion 3: TLS is always validated; an internal CA is trusted per profile from its PEM bundle.</summary>
public sealed class TlsTests : IDisposable
{
    private readonly TestCertificates _certificates = new();

    public void Dispose() => _certificates.Dispose();

    private static Task<LocalServer> HttpsServerAsync(System.Security.Cryptography.X509Certificates.X509Certificate2 certificate) =>
        LocalServer.StartAsync(routes => routes.MapGet("/tfs/{collection}/_apis/distributedtask/pools",
            () => Results.Text("{\"count\":0,\"value\":[]}", "application/json")), certificate);

    private static AdoConnection Connection(Uri baseUrl, string? bundle) => new()
    {
        BaseUrl = baseUrl,
        AuthMode = AdoAuthMode.Pat,
        Secret = "example-pat",
        TrustedCaBundlePath = bundle,
    };

    [Fact]
    public async Task A_server_signed_by_an_unknown_ca_is_refused()
    {
        await using var server = await HttpsServerAsync(_certificates.Server);
        using var client = AdoClient.Create(Connection(server.Address, bundle: null));

        var error = await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.Equal(AdoErrorKind.TlsFailed, error.Kind);
        Assert.Empty(server.Paths);
    }

    [Fact]
    public async Task The_profiles_ca_bundle_makes_its_internal_ca_trusted()
    {
        await using var server = await HttpsServerAsync(_certificates.Server);
        using var client = AdoClient.Create(Connection(server.Address, _certificates.CaBundlePath));

        var pools = await client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken);

        Assert.Empty(pools);
    }

    [Fact]
    public async Task A_trusted_ca_does_not_excuse_a_certificate_for_another_host_name()
    {
        await using var server = await HttpsServerAsync(_certificates.OtherName);
        using var client = AdoClient.Create(Connection(server.Address, _certificates.CaBundlePath));

        var error = await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.Equal(AdoErrorKind.TlsFailed, error.Kind);
    }

    [Fact]
    public void A_missing_bundle_gives_a_specific_error()
    {
        var missing = Path.Combine(_certificates.Folder, "no-such-bundle.pem");

        var error = Assert.Throws<AdoException>(() => TlsValidation.FromBundle(missing));

        Assert.Equal(AdoErrorKind.TlsFailed, error.Kind);
        Assert.Contains("could not be read", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_bundle_without_certificates_gives_a_specific_error()
    {
        var empty = Path.Combine(_certificates.Folder, "empty.pem");
        File.WriteAllText(empty, "not a certificate");

        var error = Assert.Throws<AdoException>(() => TlsValidation.FromBundle(empty));

        Assert.Equal(AdoErrorKind.TlsFailed, error.Kind);
        Assert.Contains("no certificates", error.Message, StringComparison.Ordinal);
    }
}
