using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Connections;

/// <summary>
/// Proves at startup that Data Protection works (F-064): a random value is encrypted and decrypted, and must come
/// back unchanged. If not, the app stops with a message that says where the keys are and what to check, instead of
/// failing later when an Admin saves a token. On IIS the usual cause is an app pool that does not load its user
/// profile, which DPAPI needs to protect the keys. The value is random and never stored or logged.
/// </summary>
public sealed partial class DataProtectionStartupCheck(
    IDataProtectionProvider provider, IOptions<DataProtectionSettings> settings, ILogger<DataProtectionStartupCheck> logger) : IHostedService
{
    private const string Purpose = "AdoPulse.StartupCheck";

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var value = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        string? roundTrip;
        Exception? failure = null;
        try
        {
            var protector = provider.CreateProtector(Purpose);
            roundTrip = protector.Unprotect(protector.Protect(value));
        }
        catch (Exception error) when (error is CryptographicException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            roundTrip = null;
            failure = error;
        }
        if (roundTrip != value)
        {
            throw new InvalidOperationException(
                $"Data Protection cannot encrypt and decrypt with its keys in '{settings.Value.KeysPath}', so saved tokens could not be read. " +
                "On IIS, set Load User Profile to True on the app pool (DPAPI needs the identity's profile) and give the app pool identity " +
                "Modify rights on the keys folder; elsewhere, check DataProtection:CertificatePath. See docs/INSTALL-IIS.md.",
                failure);
        }
        LogChecked(logger, settings.Value.KeysPath);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Data Protection checked: keys in {KeysPath} encrypt and decrypt.")]
    private static partial void LogChecked(ILogger logger, string? keysPath);
}
