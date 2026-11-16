using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AdoPulse.AzureDevOps.Http;

/// <summary>
/// The only place that customizes TLS validation (docs/SECURITY.md). A profile's PEM bundle adds its
/// internal CA as a trusted root for that profile only. Validation is never switched off: a name
/// mismatch is always refused, and a chain must still build to one of the bundle's roots.
/// </summary>
public static class TlsValidation
{
    public static RemoteCertificateValidationCallback FromBundle(string path)
    {
        var roots = new X509Certificate2Collection();
        try
        {
            roots.ImportFromPemFile(path);
        }
        catch (CryptographicException)
        {
            throw new AdoException(AdoErrorKind.TlsFailed,
                "The trusted CA bundle contains no certificates AdoPulse can read. It must be a PEM file of CA certificates.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new AdoException(AdoErrorKind.TlsFailed,
                "The trusted CA bundle could not be read. Check that the path is right and that the app may read the file.");
        }
        if (roots.Count == 0)
        {
            throw new AdoException(AdoErrorKind.TlsFailed,
                "The trusted CA bundle contains no certificates AdoPulse can read. It must be a PEM file of CA certificates.");
        }

        return (_, certificate, _, errors) =>
        {
            if (errors == SslPolicyErrors.None)
            {
                return true;
            }
            // Only an untrusted chain can be fixed by the bundle; a wrong name or a missing certificate cannot.
            if (certificate is null || errors != SslPolicyErrors.RemoteCertificateChainErrors)
            {
                return false;
            }

            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.AddRange(roots);
            // Internal CAs in an air-gapped network often publish no reachable revocation list.
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            using var server = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
            return chain.Build(server);
        };
    }
}
