using System.Net;

namespace AdoPulse.AzureDevOps.Http;

/// <summary>
/// The socket-level handler for one connection: no redirects, no cookies, no proxy surprises, TLS
/// validation always on (with the profile's own CA bundle when it has one), and Windows credentials
/// offered only to Negotiate and NTLM, only under the connection's base URL.
/// </summary>
public static class AdoTransport
{
    private static readonly string[] _windowsSchemes = ["Negotiate", "NTLM"];

    public static SocketsHttpHandler Create(AdoConnection connection, AdoClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(options);

        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            PreAuthenticate = false,
            ConnectTimeout = options.Timeout,
            Credentials = Credentials(connection),
        };
        if (!string.IsNullOrWhiteSpace(connection.TrustedCaBundlePath))
        {
            handler.SslOptions.RemoteCertificateValidationCallback = TlsValidation.FromBundle(connection.TrustedCaBundlePath);
        }
        return handler;
    }

    private static CredentialCache? Credentials(AdoConnection connection)
    {
        var credential = connection.AuthMode switch
        {
            AdoAuthMode.WindowsCredentials => WindowsAccount(connection.Username, connection.Secret),
            AdoAuthMode.Integrated => CredentialCache.DefaultNetworkCredentials,
            _ => null,
        };
        if (credential is null)
        {
            return null;
        }

        // Keyed by the base URL, so the handler offers them to no other scheme, host, port, or path.
        var cache = new CredentialCache();
        foreach (var scheme in _windowsSchemes)
        {
            cache.Add(connection.BaseUrl, scheme, credential);
        }
        return cache;
    }

    /// <summary>DOMAIN\user becomes user in DOMAIN; user@domain is passed whole, as a UPN.</summary>
    private static NetworkCredential WindowsAccount(string? username, string? password)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            throw new AdoException(AdoErrorKind.AuthFailed, "This connection has no Windows account.");
        }
        var separator = username.IndexOf('\\', StringComparison.Ordinal);
        return separator > 0
            ? new NetworkCredential(username[(separator + 1)..], password, username[..separator])
            : new NetworkCredential(username, password);
    }
}
