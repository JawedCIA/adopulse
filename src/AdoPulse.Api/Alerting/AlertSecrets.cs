using Microsoft.AspNetCore.DataProtection;

namespace AdoPulse.Api.Alerting;

/// <summary>Encrypts and decrypts the alert destinations' secrets (the SMTP password, the webhook secret).</summary>
public interface IAlertSecrets
{
    string Protect(string secret);

    string Unprotect(string protectedSecret);
}

/// <summary>ASP.NET Data Protection with a purpose of its own, so a connection secret can never be read as an alert one.</summary>
public sealed class AlertSecretProtector(IDataProtectionProvider provider) : IAlertSecrets
{
    private readonly IDataProtector _protector = provider.CreateProtector("AdoPulse.Alerting.Secret.v1");

    public string Protect(string secret) => _protector.Protect(secret);

    public string Unprotect(string protectedSecret) => _protector.Unprotect(protectedSecret);
}
