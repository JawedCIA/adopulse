using Microsoft.AspNetCore.DataProtection;

namespace AdoPulse.Api.Connections;

/// <summary>Encrypts and decrypts connection secrets with ASP.NET Data Protection. Values are never logged.</summary>
public sealed class SecretProtector(IDataProtectionProvider provider)
{
    private readonly IDataProtector _protector = provider.CreateProtector("AdoPulse.ConnectionProfiles.Secret.v1");

    public string Protect(string secret) => _protector.Protect(secret);

    public string Unprotect(string protectedSecret) => _protector.Unprotect(protectedSecret);
}
