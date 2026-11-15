using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AdoPulse.Api.Tests;

/// <summary>A throwaway self-signed certificate (PFX, no password) that protects Data Protection keys in tests.</summary>
public static class TestCertificate
{
    private static readonly Lazy<string> _path = new(Create);

    public static string PfxPath => _path.Value;

    private static string Create()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=AdoPulse test key protection", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        var folder = Path.Combine(Path.GetTempPath(), "adopulse-tests", "certificates");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"key-protection-{Guid.NewGuid():N}.pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx));
        return path;
    }
}
