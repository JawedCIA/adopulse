using System.Security.Cryptography;
using AdoPulse.AzureDevOps;
using AdoPulse.Collector;
using AdoPulse.Data;

namespace AdoPulse.Api.Connections;

/// <summary>
/// Gives the collector clients for profiles: decrypts the secret with the app's Data Protection keys
/// and builds the client through <see cref="AdoClients"/>, so the collector and Test connection share
/// one circuit breaker per profile.
/// </summary>
public sealed class CollectorClientFactory(AdoClients clients, SecretProtector secrets) : IAdoClientFactory
{
    public AdoClient Create(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        string? secret = null;
        if (profile.ProtectedSecret is not null)
        {
            try
            {
                secret = secrets.Unprotect(profile.ProtectedSecret);
            }
            catch (CryptographicException)
            {
                throw new AdoException(AdoErrorKind.AuthFailed,
                    "The saved token or password can no longer be decrypted (the encryption keys changed). Edit the connection and enter it again.");
            }
        }
        return clients.Create(profile, secret);
    }
}
