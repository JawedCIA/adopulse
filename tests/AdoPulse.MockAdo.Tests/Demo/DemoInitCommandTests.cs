using System.Security.Cryptography.X509Certificates;
using AdoPulse.MockAdo.Demo;

namespace AdoPulse.MockAdo.Tests.Demo;

/// <summary>
/// F-075: `AdoPulse.MockAdo demo-init` makes the Docker demo's throwaway files: a demo CA and the mock's TLS
/// certificate, the mock's PAT and admin key, and the AdoPulse side's secrets and key-protection certificate.
/// </summary>
public sealed class DemoInitCommandTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("adopulse-demo-").FullName;
    private readonly StringWriter _output = new();
    private readonly StringWriter _errors = new();

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
        _output.Dispose();
        _errors.Dispose();
    }

    private Task<int> RunAsync(params string[] args) =>
        DemoInitCommand.RunAsync(args, _output, _errors, TestContext.Current.CancellationToken);

    private string PathOf(string relative) => Path.Combine(_folder, relative);

    private string Read(string relative) => File.ReadAllText(PathOf(relative));

    [Fact]
    public async Task Makes_a_tls_certificate_for_the_mock_that_the_demo_ca_alone_vouches_for()
    {
        Assert.Equal(0, await RunAsync("--out", _folder, "--host", "mock"));

        using var ca = X509Certificate2.CreateFromPem(Read("ca.pem"));
        using var server = X509Certificate2.CreateFromPemFile(PathOf("mock/tls.pem"), PathOf("mock/tls.key"));
        Assert.True(server.HasPrivateKey);
        Assert.True(server.MatchesHostname("mock"));
        Assert.False(server.MatchesHostname("example.com"));
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(ca);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.ApplicationPolicy.Add(new System.Security.Cryptography.Oid("1.3.6.1.5.5.7.3.1"));
        Assert.True(chain.Build(server), string.Join(", ", chain.ChainStatus.Select(status => status.Status)));
        Assert.False(File.Exists(PathOf("ca.key")));
    }

    [Fact]
    public async Task Gives_the_mock_and_adopulse_the_same_random_pat_and_a_separate_admin_key()
    {
        Assert.Equal(0, await RunAsync("--out", _folder, "--host", "mock"));

        var pat = Read("mock/secrets/MockAdo__Pat");
        Assert.Equal(pat, Read("adopulse/secrets/Connections__Seed__0__Secret"));
        Assert.True(pat.Length >= 32);
        var adminKey = Read("mock/secrets/MockAdo__AdminKey");
        Assert.True(adminKey.Length >= 32);
        Assert.NotEqual(pat, adminKey);
        Assert.False(File.Exists(PathOf("adopulse/secrets/MockAdo__AdminKey")));
    }

    [Fact]
    public async Task Makes_a_key_protection_certificate_that_opens_with_its_password_secret()
    {
        Assert.Equal(0, await RunAsync("--out", _folder, "--host", "mock"));

        var password = Read("adopulse/secrets/DataProtection__CertificatePassword");
        using var certificate = X509CertificateLoader.LoadPkcs12FromFile(PathOf("adopulse/key-protection.pfx"), password);
        Assert.True(certificate.HasPrivateKey);
    }

    [Fact]
    public async Task A_second_run_keeps_what_the_first_made_so_saved_tokens_stay_readable()
    {
        Assert.Equal(0, await RunAsync("--out", _folder, "--host", "mock"));
        var before = Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories)
            .ToDictionary(path => path, File.ReadAllBytes);

        Assert.Equal(0, await RunAsync("--out", _folder, "--host", "mock"));

        Assert.All(before, file => Assert.Equal(file.Value, File.ReadAllBytes(file.Key)));
        Assert.Contains("already made", _output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Prints_no_secret()
    {
        Assert.Equal(0, await RunAsync("--out", _folder, "--host", "mock"));

        var printed = _output + "\n" + _errors;
        Assert.DoesNotContain(Read("mock/secrets/MockAdo__Pat"), printed, StringComparison.Ordinal);
        Assert.DoesNotContain(Read("mock/secrets/MockAdo__AdminKey"), printed, StringComparison.Ordinal);
        Assert.DoesNotContain(Read("adopulse/secrets/DataProtection__CertificatePassword"), printed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_its_owner_can_read_the_secrets_and_keys()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Equal(0, await RunAsync("--out", _folder, "--host", "mock"));

        foreach (var file in new[] { "mock/tls.key", "mock/secrets/MockAdo__Pat", "mock/secrets/MockAdo__AdminKey",
            "adopulse/secrets/Connections__Seed__0__Secret", "adopulse/secrets/DataProtection__CertificatePassword",
            "adopulse/key-protection.pfx" })
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(PathOf(file)));
        }
    }

    [Fact]
    public async Task The_mock_starts_with_its_pat_and_admin_key_read_from_the_secret_files()
    {
        Assert.Equal(0, await RunAsync("--out", _folder, "--host", "mock"));

        Assert.Null(await StartupProbe.StartAsync(pat: null, adminKey: null, secretsDirectory: PathOf("mock/secrets")));
    }

    [Fact]
    public async Task A_secrets_directory_that_does_not_exist_stops_the_mock_and_names_the_setting()
    {
        var error = await StartupProbe.StartAsync(pat: null, adminKey: null, secretsDirectory: PathOf("missing"));

        Assert.NotNull(error);
        Assert.Contains("Secrets:Directory", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData]
    [InlineData("--out")]
    [InlineData("--host", "mock")]
    [InlineData("--out", "x", "--host", "not a host!")]
    public async Task Needs_a_folder_and_a_host_name(params string[] args)
    {
        Assert.Equal(1, await RunAsync(args));
        Assert.Contains("Usage: AdoPulse.MockAdo demo-init", _errors.ToString(), StringComparison.Ordinal);
    }
}
