using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace AdoPulse.MockAdo.Demo;

/// <summary>
/// <c>AdoPulse.MockAdo demo-init --out &lt;folder&gt; --host &lt;name&gt;</c> (F-075): makes the Docker demo's throwaway files
/// in a demo-only volume, once. A second run keeps what the first made, so tokens AdoPulse saved stay readable.
/// <list type="bullet">
/// <item><c>ca.pem</c>: a demo CA (its key is never written, so nothing else can be signed with it).</item>
/// <item><c>mock/tls.pem</c>, <c>mock/tls.key</c>: the mock's HTTPS certificate for <c>--host</c>, signed by the CA.</item>
/// <item><c>mock/secrets/</c>: the mock's PAT and admin key, as secret files (MockAdo__Pat, MockAdo__AdminKey).</item>
/// <item><c>adopulse/secrets/</c>: the same PAT for AdoPulse's seeded connection, and the key-protection certificate's
/// password; <c>adopulse/key-protection.pfx</c>: that certificate.</item>
/// </list>
/// Secrets and keys are readable by their owner only, and none is ever printed.
/// </summary>
public static partial class DemoInitCommand
{
    public const string Name = "demo-init";

    private const string Usage = "Usage: AdoPulse.MockAdo demo-init --out <folder> --host <host name of the mock>";
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);

        string? folder = null;
        string? host = null;
        for (var index = 0; index + 1 < args.Length; index += 2)
        {
            switch (args[index])
            {
                case "--out": folder = args[index + 1]; break;
                case "--host": host = args[index + 1]; break;
                default: folder = null; host = null; index = args.Length; break;
            }
        }
        if (args.Length % 2 != 0 || string.IsNullOrWhiteSpace(folder) || host is null || !HostName().IsMatch(host))
        {
            await errors.WriteLineAsync(Usage);
            return 1;
        }

        var marker = Path.Combine(folder, "adopulse", "key-protection.pfx");
        if (File.Exists(marker))
        {
            await output.WriteLineAsync($"The demo's certificates and secrets were already made in {folder}; they were kept.");
            return 0;
        }

        Directory.CreateDirectory(Path.Combine(folder, "mock", "secrets"));
        Directory.CreateDirectory(Path.Combine(folder, "adopulse", "secrets"));

        var notBefore = DateTimeOffset.UtcNow.AddDays(-1);
        var notAfter = notBefore.AddYears(2);
        using var caKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var caRequest = new CertificateRequest("CN=AdoPulse demo CA (throwaway)", caKey, HashAlgorithmName.SHA256);
        caRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        caRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        caRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(caRequest.PublicKey, false));
        using var ca = caRequest.CreateSelfSigned(notBefore, notAfter.AddDays(1));

        using var serverKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var serverRequest = new CertificateRequest($"CN={host}", serverKey, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(host);
        serverRequest.CertificateExtensions.Add(names.Build());
        serverRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        serverRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        serverRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        serverRequest.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(ca, true, false));
        using var server = serverRequest.Create(ca, notBefore, notAfter, RandomNumberGenerator.GetBytes(16));

        var pat = RandomNumberGenerator.GetString(Alphabet, 40);
        var adminKey = RandomNumberGenerator.GetString(Alphabet, 40);
        var pfxPassword = RandomNumberGenerator.GetString(Alphabet, 40);
        using var protectionKey = RSA.Create(3072);
        var protectionRequest = new CertificateRequest(
            "CN=AdoPulse demo key protection (throwaway)", protectionKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var protection = protectionRequest.CreateSelfSigned(notBefore, notAfter);

        await WriteAsync(Path.Combine(folder, "ca.pem"), ca.ExportCertificatePem(), secret: false, cancellationToken);
        await WriteAsync(Path.Combine(folder, "mock", "tls.pem"), server.ExportCertificatePem(), secret: false, cancellationToken);
        await WriteAsync(Path.Combine(folder, "mock", "tls.key"), serverKey.ExportPkcs8PrivateKeyPem(), secret: true, cancellationToken);
        await WriteAsync(Path.Combine(folder, "mock", "secrets", "MockAdo__Pat"), pat, secret: true, cancellationToken);
        await WriteAsync(Path.Combine(folder, "mock", "secrets", "MockAdo__AdminKey"), adminKey, secret: true, cancellationToken);
        await WriteAsync(Path.Combine(folder, "adopulse", "secrets", "Connections__Seed__0__Secret"), pat, secret: true, cancellationToken);
        await WriteAsync(Path.Combine(folder, "adopulse", "secrets", "DataProtection__CertificatePassword"), pfxPassword, secret: true, cancellationToken);
        // The marker file comes last: a run stopped part-way is redone in full next time.
        await WriteBytesAsync(marker, protection.Export(X509ContentType.Pfx, pfxPassword), cancellationToken);

        await output.WriteLineAsync($"Made the demo's certificates and secrets in {folder} (mock host: {host}). They are throwaway and for the demo only.");
        return 0;
    }

    private static async Task WriteAsync(string path, string text, bool secret, CancellationToken cancellationToken)
    {
        if (secret)
        {
            await WriteBytesAsync(path, System.Text.Encoding.UTF8.GetBytes(text), cancellationToken);
            return;
        }
        await File.WriteAllTextAsync(path, text, cancellationToken);
    }

    private static async Task WriteBytesAsync(string path, byte[] content, CancellationToken cancellationToken)
    {
        // Created owner-only from the start, so the secret is never readable by others, not even briefly.
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = OwnerOnly;
        }
        await using var stream = new FileStream(path, options);
        await stream.WriteAsync(content, cancellationToken);
    }

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$")]
    private static partial Regex HostName();
}
