using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AdoPulse.Api.Tests.Alerting.Support;

/// <summary>
/// A throwaway internal CA and a server certificate for "localhost" signed by it, like an
/// enterprise PKI. Created per test run in memory; the CA's PEM is written to a temp file.
/// </summary>
public sealed class AlertCertificates : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("adopulse-alert-ca-").FullName;

    public AlertCertificates()
    {
        using var caKey = RSA.Create(2048);
        var caRequest = new CertificateRequest("CN=AdoPulse Test Internal CA", caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        caRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        caRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        Ca = caRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));

        Server = SignedBy(Ca, "localhost");
        OtherName = SignedBy(Ca, "not-this-host.example");

        CaBundlePath = Path.Combine(_folder, "internal-ca.pem");
        File.WriteAllText(CaBundlePath, Ca.ExportCertificatePem());
    }

    public X509Certificate2 Ca { get; }

    /// <summary>For "localhost", signed by <see cref="Ca"/>, with its private key.</summary>
    public X509Certificate2 Server { get; }

    /// <summary>Signed by <see cref="Ca"/> but for another host name.</summary>
    public X509Certificate2 OtherName { get; }

    public string CaBundlePath { get; }

    public string Folder => _folder;

    private static X509Certificate2 SignedBy(X509Certificate2 ca, string dnsName)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={dnsName}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(dnsName);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        var serial = RandomNumberGenerator.GetBytes(16);
        using var signed = request.Create(ca, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(29), serial);
        // Kestrel on Linux needs an exportable key; round-trip through PKCS#12.
        return X509CertificateLoader.LoadPkcs12(signed.CopyWithPrivateKey(key).Export(X509ContentType.Pkcs12), null);
    }

    public void Dispose()
    {
        Ca.Dispose();
        Server.Dispose();
        OtherName.Dispose();
        Directory.Delete(_folder, recursive: true);
    }
}
