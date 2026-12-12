using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AdoPulse.Api.Hosting;
using Microsoft.Extensions.Configuration;

namespace AdoPulse.Api.Tests.Hosting;

/// <summary>F-075: Docker secrets (one file per setting) read as configuration, so no secret sits in an environment variable.</summary>
public sealed class SecretFilesTests : IDisposable
{
    // Made fresh for each test, so no password is written in the source.
    private readonly string _pfxPassword = $"sentinel-{Guid.NewGuid():N}";

    private readonly string _folder = Directory.CreateTempSubdirectory("adopulse-secrets-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Secrets(params (string Name, string Value)[] files)
    {
        var secrets = Directory.CreateDirectory(Path.Combine(_folder, "secrets")).FullName;
        foreach (var (name, value) in files)
        {
            File.WriteAllText(Path.Combine(secrets, name), value);
        }
        return secrets;
    }

    private string PasswordProtectedPfx()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=AdoPulse key protection", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        var path = Path.Combine(_folder, "key-protection.pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, _pfxPassword));
        return path;
    }

    [Fact]
    public void Each_file_in_the_secrets_directory_is_a_setting_named_by_the_file_with_double_underscores_as_sections()
    {
        var secrets = Secrets(("Connections__Seed__0__Secret", "sentinel-pat-75\n"), ("Plain", "value"));
        var builder = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Secrets:Directory"] = secrets });

        var configuration = SecretFiles.AddTo(builder).Build();

        Assert.Equal("sentinel-pat-75", configuration["Connections:Seed:0:Secret"]);
        Assert.Equal("value", configuration["Plain"]);
    }

    [Fact]
    public void Nothing_is_read_without_a_secrets_directory()
    {
        var builder = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Plain"] = "kept" });

        var configuration = SecretFiles.AddTo(builder).Build();

        Assert.Equal("kept", configuration["Plain"]);
    }

    [Fact]
    public void A_secrets_directory_that_does_not_exist_is_an_error_naming_the_setting()
    {
        var builder = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Secrets:Directory"] = Path.Combine(_folder, "missing"),
        });

        var error = Assert.Throws<InvalidOperationException>(() => SecretFiles.AddTo(builder));

        Assert.Contains("Secrets:Directory", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Command_line_tools_read_the_secrets_directory_too()
    {
        var secrets = Secrets(("DataProtection__CertificatePassword", _pfxPassword));

        var configuration = CommandLineConfiguration.Build([$"--Secrets:Directory={secrets}"]);

        Assert.Equal(_pfxPassword, configuration["DataProtection:CertificatePassword"]);
    }

    [Fact]
    public async Task The_app_starts_with_a_password_protected_certificate_whose_password_is_a_secret_file()
    {
        var secrets = Secrets(("DataProtection__CertificatePassword", _pfxPassword + "\n"));

        var error = await StartupProbe.StartAsync(new Dictionary<string, string?>
        {
            ["Secrets:Directory"] = secrets,
            ["DataProtection:CertificatePath"] = PasswordProtectedPfx(),
        });

        Assert.Null(error);
    }

    [Fact]
    public async Task A_missing_or_wrong_certificate_password_stops_startup_and_names_the_setting_not_the_password()
    {
        var pfx = PasswordProtectedPfx();

        var missing = await StartupProbe.StartAsync(new Dictionary<string, string?> { ["DataProtection:CertificatePath"] = pfx });
        var wrong = await StartupProbe.StartAsync(new Dictionary<string, string?>
        {
            ["DataProtection:CertificatePath"] = pfx,
            ["DataProtection:CertificatePassword"] = "sentinel-wrong-password",
        });

        foreach (var error in new[] { missing, wrong })
        {
            Assert.NotNull(error);
            Assert.Contains("DataProtection:CertificatePassword", error.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("sentinel-wrong-password", error.ToString(), StringComparison.Ordinal);
        }
    }
}
